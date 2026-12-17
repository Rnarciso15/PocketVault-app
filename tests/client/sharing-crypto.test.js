// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import * as hpke from "../../src/PocketVault.BrowserCore/src/sharing/hpke-p256.js";
import * as envelope from "../../src/PocketVault.BrowserCore/src/sharing/share-envelope.js";
import * as identityModule from "../../src/PocketVault.BrowserCore/src/sharing/sharing-identity.js";

const hex = text => Uint8Array.from(text.match(/../g), pair => parseInt(pair, 16));
const OWNER = "11111111-2222-4333-8444-555555555555";
const RECIPIENT = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
const SHARE = "01234567-89ab-4cde-8f01-23456789abcd";
const aesKey = () => crypto.subtle.generateKey({ name: "AES-GCM", length: 256 }, false, ["encrypt", "decrypt"]);

// RFC 9180, Apêndice A.3.1 (DHKEM(P-256, HKDF-SHA256), HKDF-SHA256, AES-128-GCM), modo base, sequência 0 — os mesmos vetores do C#.
const vector = {
    info: hex("4f6465206f6e2061204772656369616e2055726e"),
    skEm: hex("4995788ef4b9d6132b249ce59a77281493eb39af373d236a1fe415cb0c2d7beb"),
    pkEm: hex("04a92719c6195d5085104f469a8b9814d5838ff72b60501e2c4466e5e67b325ac98536d7b61a1af4b78e5b7f951c0900be863c403ce65c9bfcb9382657222d18c4"),
    skRm: hex("f3ce7fdae57e1a310d87f1ebbde6f328be0a99cdbcadf4d6589cf29de4b8ffd2"),
    pkRm: hex("04fe8c19ce0905191ebc298a9245792531f26f0cece2460639e8bc39cb7f706a826a779b4cf969b8a0e539c7f62fb3d30ad6aa8f80e30f1d128aafd68a2ce72ea0"),
    pt: hex("4265617574792069732074727574682c20747275746820626561757479"),
    aad: hex("436f756e742d30"),
    ct: hex("5ad590bb8baa577f8619db35a36311226a896e7342a6d836d8b7bcd2f20b6c7f9076ac232e3ab2523f39513434")
};

test("HPKE seal reproduces the RFC 9180 A.3 vector byte for byte", async () => {
    const sealed = await hpke.seal(vector.pkRm, vector.info, vector.aad, vector.pt, { aes256: false, ephemeral: { privateKey: vector.skEm, publicKey: vector.pkEm } });
    assert.deepEqual(sealed.enc, vector.pkEm);
    assert.deepEqual(sealed.ciphertext, vector.ct);
});

test("HPKE open reproduces the RFC 9180 A.3 vector", async () => {
    assert.deepEqual(await hpke.open(vector.skRm, vector.pkRm, vector.pkEm, vector.info, vector.aad, vector.ct, { aes256: false }), vector.pt);
});

test("HPKE binds info, aad and the recipient, and every seal uses a fresh ephemeral key", async () => {
    const pair = await hpke.generateEncapsulationKeyPair();
    const message = new TextEncoder().encode("synthetic item key");
    const sealed = await hpke.seal(pair.publicKey, hex("01"), hex("02"), message);
    assert.deepEqual(await hpke.open(pair.privateKey, pair.publicKey, sealed.enc, hex("01"), hex("02"), sealed.ciphertext), message);
    await assert.rejects(() => hpke.open(pair.privateKey, pair.publicKey, sealed.enc, hex("03"), hex("02"), sealed.ciphertext), hpke.HpkeError);
    await assert.rejects(() => hpke.open(pair.privateKey, pair.publicKey, sealed.enc, hex("01"), hex("03"), sealed.ciphertext), hpke.HpkeError);
    const other = await hpke.generateEncapsulationKeyPair();
    await assert.rejects(() => hpke.open(other.privateKey, other.publicKey, sealed.enc, hex("01"), hex("02"), sealed.ciphertext), hpke.HpkeError);
    const tampered = sealed.ciphertext.slice(); tampered[0] ^= 1;
    await assert.rejects(() => hpke.open(pair.privateKey, pair.publicKey, sealed.enc, hex("01"), hex("02"), tampered), hpke.HpkeError);
    const again = await hpke.seal(pair.publicKey, hex("01"), hex("02"), message);
    assert.notDeepEqual(again.enc, sealed.enc);
    await assert.rejects(() => hpke.seal(new Uint8Array(65), hex("01"), hex("02"), message), hpke.HpkeError);
});

test("Guid bytes follow the .NET mixed-endian layout", () => {
    assert.deepEqual(envelope.guidToBytes("00112233-4455-6677-8899-aabbccddeeff"), hex("33221100554477668899aabbccddeeff"));
});

async function party(accountId) {
    const identity = await identityModule.generateIdentity(accountId);
    const signingKey = await envelope.importSigningPrivateKey(identity.signing.privateKey, identity.signing.publicKey);
    return { identity, signingKey };
}

async function sealedShare(owner, recipient, content = new TextEncoder().encode("synthetic credential")) {
    return envelope.seal({
        shareId: SHARE, ownerAccountId: OWNER, recipientAccountId: RECIPIENT, itemType: envelope.ShareItemType.credential, itemVersion: 3, content,
        recipientEncapsulationPublicKey: recipient.identity.encapsulation.publicKey, senderSigningKey: owner.signingKey
    });
}

const openOptions = (recipient, owner) => ({
    expectedRecipient: RECIPIENT, recipientPrivateKey: recipient.identity.encapsulation.privateKey,
    recipientPublicKey: recipient.identity.encapsulation.publicKey, senderSigningPublicKey: owner.identity.signing.publicKey
});

test("the envelope round-trips and every field is authenticated", async () => {
    const owner = await party(OWNER), recipient = await party(RECIPIENT);
    const sealed = await sealedShare(owner, recipient);
    assert.equal(new TextDecoder().decode(await envelope.open(sealed, openOptions(recipient, owner))), "synthetic credential");
    assert.equal(await envelope.verifySignature(sealed, owner.identity.signing.publicKey), true);

    for (const [field, mutate] of [
        ["payload", e => { e.payload = e.payload.slice(); e.payload[0] ^= 1; }],
        ["wrappedItemKey", e => { e.wrappedItemKey = e.wrappedItemKey.slice(); e.wrappedItemKey[0] ^= 1; }],
        ["enc", e => { e.enc = e.enc.slice(); e.enc[5] ^= 1; }],
        ["nonce", e => { e.nonce = e.nonce.slice(); e.nonce[0] ^= 1; }],
        ["signature", e => { e.signature = e.signature.slice(); e.signature[0] ^= 1; }],
        ["shareId", e => { e.shareId = "01234567-89ab-4cde-8f01-23456789abce"; }],
        ["ownerAccountId", e => { e.ownerAccountId = "11111111-2222-4333-8444-555555555556"; }],
        ["itemVersion", e => { e.itemVersion = 4; }],
        ["itemType", e => { e.itemType = envelope.ShareItemType.note; }]
    ]) {
        const copy = { ...sealed }; mutate(copy);
        await assert.rejects(() => envelope.open(copy, openOptions(recipient, owner)), envelope.ShareEnvelopeError, `${field} must be authenticated`);
    }
});

test("another recipient, a substituted sender key or a wrong expected recipient cannot open the share", async () => {
    const owner = await party(OWNER), recipient = await party(RECIPIENT), intruder = await party("cccccccc-dddd-4eee-8fff-000000000000");
    const sealed = await sealedShare(owner, recipient);
    await assert.rejects(() => envelope.open(sealed, { ...openOptions(recipient, owner), recipientPrivateKey: intruder.identity.encapsulation.privateKey, recipientPublicKey: intruder.identity.encapsulation.publicKey }), envelope.ShareEnvelopeError);
    await assert.rejects(() => envelope.open(sealed, { ...openOptions(recipient, owner), senderSigningPublicKey: intruder.identity.signing.publicKey }), envelope.ShareEnvelopeError);
    await assert.rejects(() => envelope.open(sealed, { ...openOptions(recipient, owner), expectedRecipient: OWNER }), envelope.ShareEnvelopeError);
    assert.equal(await envelope.verifySignature(sealed, intruder.identity.signing.publicKey), false);
});

test("self-shares and invalid items are refused before any cryptography", async () => {
    const owner = await party(OWNER);
    const base = { shareId: SHARE, ownerAccountId: OWNER, recipientAccountId: RECIPIENT, itemType: 1, itemVersion: 1, content: new Uint8Array(1), recipientEncapsulationPublicKey: owner.identity.encapsulation.publicKey, senderSigningKey: owner.signingKey };
    await assert.rejects(() => envelope.seal({ ...base, recipientAccountId: OWNER }), TypeError);
    await assert.rejects(() => envelope.seal({ ...base, itemType: 9 }), TypeError);
    await assert.rejects(() => envelope.seal({ ...base, itemVersion: 0 }), TypeError);
    await assert.rejects(() => envelope.seal({ ...base, shareId: "00000000-0000-0000-0000-000000000000" }), TypeError);
});

test("the identity self-certifies, and tampering with any certified field breaks it", async () => {
    const { identity } = await party(OWNER);
    const publicIdentity = { accountId: OWNER, signingPublicKey: identity.signing.publicKey, encapsulationPublicKey: identity.encapsulation.publicKey, keyVersion: 1, selfSignature: identity.selfSignature };
    assert.equal(await identityModule.verifySelfCertification(publicIdentity), true);
    assert.equal(await identityModule.verifySelfCertification({ ...publicIdentity, keyVersion: 2 }), false);
    assert.equal(await identityModule.verifySelfCertification({ ...publicIdentity, accountId: RECIPIENT }), false);
    const other = await party(RECIPIENT);
    assert.equal(await identityModule.verifySelfCertification({ ...publicIdentity, encapsulationPublicKey: other.identity.encapsulation.publicKey }), false);
    // A auto-certificação NÃO prova a quem pertence a chave: um impostor certifica a sua própria chave sob o mesmo identificador.
    const impostor = await party(OWNER);
    assert.equal(await identityModule.verifySelfCertification({ accountId: OWNER, signingPublicKey: impostor.identity.signing.publicKey, encapsulationPublicKey: impostor.identity.encapsulation.publicKey, keyVersion: 1, selfSignature: impostor.identity.selfSignature }), true);
});

const pub = identity => ({ accountId: identity.accountId, signingPublicKey: identity.signing.publicKey, encapsulationPublicKey: identity.encapsulation.publicKey, keyVersion: identity.keyVersion, selfSignature: identity.selfSignature });

test("the safety number is deterministic, symmetric, 60 digits and changes with any key", async () => {
    const a = (await party(OWNER)).identity, b = (await party(RECIPIENT)).identity;
    const ab = await identityModule.safetyNumber(pub(a), pub(b));
    const ba = await identityModule.safetyNumber(pub(b), pub(a));
    assert.equal(ab, ba);
    assert.match(ab, /^(\d{5} ){11}\d{5}$/);
    assert.equal(await identityModule.safetyNumber(pub(a), pub(b)), ab);
    const rotated = (await party(RECIPIENT)).identity;
    assert.notEqual(await identityModule.safetyNumber(pub(a), pub(rotated)), ab);
    const bumped = { ...pub(b), keyVersion: 2 };
    assert.notEqual(await identityModule.safetyNumber(pub(a), bumped), ab);
});

test("the contact code authenticates the identity the server returns", async () => {
    const { identity } = await party(OWNER);
    const code = await identityModule.contactCode(pub(identity));
    assert.match(code, /^pv1\.[0-9a-f-]{36}\.[0-9a-f]{32}$/);
    assert.equal(await identityModule.contactCodeMatches(code, pub(identity)), true);
    assert.equal(await identityModule.contactCodeMatches(code.toUpperCase(), pub(identity)), true);
    const substituted = (await party(OWNER)).identity;
    assert.equal(await identityModule.contactCodeMatches(code, pub(substituted)), false);
    assert.equal(await identityModule.contactCodeMatches("pv1.nonsense", pub(identity)), false);
    assert.equal(await identityModule.contactCodeMatches(code.replace(OWNER, RECIPIENT), pub(identity)), false);
});

test("private keys are only recoverable with the vault-derived key, the same account and the same key version", async () => {
    const { identity } = await party(OWNER);
    const wrapKey = await aesKey();
    const blob = await identityModule.wrapIdentity(identity, wrapKey);
    assert.equal(blob.length, identityModule.WRAPPED_IDENTITY_LENGTH);
    assert.equal(new TextDecoder("latin1").decode(blob).includes("pocketvault"), false);

    const restored = await identityModule.unwrapIdentity(blob, wrapKey, pub(identity));
    assert.deepEqual(restored.signing.privateKey, identity.signing.privateKey);
    assert.deepEqual(restored.encapsulation.privateKey, identity.encapsulation.privateKey);

    await assert.rejects(async () => identityModule.unwrapIdentity(blob, await aesKey(), pub(identity)), identityModule.SharingIdentityError);
    await assert.rejects(() => identityModule.unwrapIdentity(blob, wrapKey, { ...pub(identity), accountId: RECIPIENT }), identityModule.SharingIdentityError);
    await assert.rejects(() => identityModule.unwrapIdentity(blob, wrapKey, { ...pub(identity), keyVersion: 2 }), identityModule.SharingIdentityError);
    const flipped = blob.slice(); flipped[20] ^= 1;
    await assert.rejects(() => identityModule.unwrapIdentity(flipped, wrapKey, pub(identity)), identityModule.SharingIdentityError);
    // Chaves privadas que não correspondem às públicas publicadas são recusadas.
    const stranger = (await party(OWNER)).identity;
    await assert.rejects(() => identityModule.unwrapIdentity(blob, wrapKey, pub(stranger)), identityModule.SharingIdentityError);
});

test("contact trust detects a silent key replacement and blocks sharing until it is verified again", async () => {
    const backing = new Map();
    const trust = identityModule.createContactTrust({ get: id => backing.get(id) ?? null, set: (id, value) => backing.set(id, value), delete: id => backing.delete(id) });
    const original = pub((await party(RECIPIENT)).identity);
    assert.equal((await trust.evaluate(original)).state, "unverified");
    assert.equal(trust.canShare("unverified"), false);
    assert.equal(trust.canShare("unverified", { acknowledgeUnverified: true }), true);

    await trust.verify(original);
    assert.equal((await trust.evaluate(original)).state, "verified");
    assert.equal(trust.canShare("verified"), true);

    const replaced = pub((await party(RECIPIENT)).identity);
    assert.equal((await trust.evaluate(replaced)).state, "changed");
    assert.equal(trust.canShare("changed"), false);
    assert.equal(trust.canShare("changed", { acknowledgeUnverified: true }), false);
    assert.equal((await trust.evaluate({ ...original, keyVersion: 2 })).state, "changed");

    await trust.verify(replaced);
    assert.equal((await trust.evaluate(replaced)).state, "verified");
    await trust.forget(RECIPIENT);
    assert.equal((await trust.evaluate(replaced)).state, "unverified");
});

test("the local contact store keeps only fingerprints and survives an unavailable storage", async () => {
    const broken = { getItem() { throw new Error("blocked"); }, setItem() { throw new Error("blocked"); }, removeItem() { throw new Error("blocked"); } };
    const store = identityModule.createLocalContactStore(OWNER, broken);
    store.set("x", { fingerprint: "aa" });
    assert.deepEqual(store.get("x"), { fingerprint: "aa" });
    store.delete("x");
    assert.equal(store.get("x"), null);
    const items = new Map();
    const working = { getItem: key => items.get(key) ?? null, setItem: (key, value) => items.set(key, value), removeItem: key => items.delete(key) };
    const persistent = identityModule.createLocalContactStore(OWNER, working);
    persistent.set("y", { fingerprint: "bb" });
    assert.equal([...items.keys()].every(key => key.startsWith(`pocketvault.contacts.${OWNER}.`)), true);
    assert.equal([...items.values()].some(value => /private|secret|key/i.test(value)), false);
});

test("the sharing modules never touch the network, storage of secrets, the console or dynamic code", async () => {
    const { readFile } = await import("node:fs/promises");
    for (const name of ["hpke-p256.js", "share-envelope.js", "sharing-identity.js"]) {
        const text = await readFile(new URL(`../../src/PocketVault.BrowserCore/src/sharing/${name}`, import.meta.url), "utf8");
        assert.doesNotMatch(text, /fetch\(|XMLHttpRequest|sendBeacon|console\.|eval\(|new Function|innerHTML|document\.cookie|sessionStorage|indexedDB|Math\.random/, name);
    }
});

test("format 2 signs the expiry and both key versions, enforces the expiry and refuses format 1", async () => {
    const owner = await party(OWNER), recipient = await party(RECIPIENT);
    const unix = Math.floor(Date.now() / 1000) + 3600;
    const sealed = await envelope.seal({
        shareId: SHARE, ownerAccountId: OWNER, recipientAccountId: RECIPIENT, itemType: envelope.ShareItemType.credential, itemVersion: 1,
        content: new TextEncoder().encode("synthetic"), recipientEncapsulationPublicKey: recipient.identity.encapsulation.publicKey, senderSigningKey: owner.signingKey,
        ownerKeyVersion: 3, recipientKeyVersion: 4, expiresUnix: unix
    });
    assert.equal(sealed.format, 2);
    const options = { ...openOptions(recipient, owner), now: Date.now() };
    assert.equal(new TextDecoder().decode(await envelope.open(sealed, options)), "synthetic");
    for (const forged of [{ expiresUnix: unix + 86400 }, { expiresUnix: 0 }, { ownerKeyVersion: 4 }, { recipientKeyVersion: 5 }, { format: 1 }])
        await assert.rejects(() => envelope.open({ ...sealed, ...forged }, options), envelope.ShareEnvelopeError, JSON.stringify(forged));
    await assert.rejects(() => envelope.open(sealed, { ...options, now: (unix + 1) * 1000 }), envelope.ShareEnvelopeError, "expired");
    // Domínio da assinatura: a assinatura da envolvente nunca valida como auto-certificação da identidade.
    const signature = sealed.signature;
    assert.equal(await identityModule.verifySelfCertification({ accountId: OWNER, signingPublicKey: owner.identity.signing.publicKey, encapsulationPublicKey: owner.identity.encapsulation.publicKey, keyVersion: 1, selfSignature: signature }), false);
});
