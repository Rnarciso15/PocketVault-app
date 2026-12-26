// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Ponta a ponta no cliente com duas contas fictícias e um servidor simulado que só guarda bytes opacos (ADR-0100).
import assert from "node:assert/strict";
import test from "node:test";
import { createBrowserVaultSession } from "../../src/PocketVault.BrowserCore/src/sessions/browser-vault-session.js";
import { createSharingClient, SharingClientError } from "../../src/PocketVault.Web/Client/security/sharing-client.js";

const ALICE = "11111111-2222-4333-8444-555555555555";
const BOB = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";

/** Servidor simulado: valida só o que o real valida (cookie = conta, forma) e guarda bytes. */
function createFakeServer() {
    const identities = new Map(), shares = new Map(), blocks = new Set();
    let quotaFull = false;
    const json = (status, body) => ({ status, ok: status >= 200 && status < 300, json: async () => body });
    const handler = account => async (url, init = {}) => {
        const method = init.method ?? "GET";
        const path = new URL(url, "https://pv.test").pathname.replace("/api/account/sharing", "");
        const body = init.body ? JSON.parse(init.body) : null;
        if (url === "/api/auth/antiforgery") return json(200, { requestToken: "synthetic-token" });
        if (method !== "GET" && init.headers?.RequestVerificationToken !== "synthetic-token") return json(400, {});
        if (path === "/me") return json(200, { accountId: account });
        if (path === "/identity" && method === "GET") { const i = identities.get(account); return i ? json(200, { accountId: account, ...i }) : json(404, {}); }
        if (path === "/identity" && method === "PUT") {
            const current = identities.get(account);
            if (body.keyVersion !== (current ? current.keyVersion + 1 : 1)) return json(409, {});
            identities.set(account, { ...body });
            if (current) for (const share of shares.values()) if (share.ownerAccountId === account) share.state = "revoked";
            return json(204, null);
        }
        const contact = /^\/contacts\/(.+)$/.exec(path);
        if (contact) { const i = identities.get(contact[1]); return i ? json(200, { accountId: contact[1], signingPublicKey: i.signingPublicKey, encapsulationPublicKey: i.encapsulationPublicKey, keyVersion: i.keyVersion, selfSignature: i.selfSignature }) : json(404, {}); }
        if (path === "/shares" && method === "POST") {
            if (quotaFull) return json(413, {});
            if (!identities.get(body.recipientAccountId) || blocks.has(`${body.recipientAccountId}>${account}`)) return json(404, {});
            shares.set(body.shareId, { ...body, ownerAccountId: account, format: 2, state: "pending", createdUtc: new Date().toISOString() });
            return json(201, null);
        }
        if (path === "/shares/sent") return json(200, [...shares.values()].filter(s => s.ownerAccountId === account).map(s => ({ shareId: s.shareId, recipientAccountId: s.recipientAccountId, state: s.state })));
        if (path === "/shares/received") return json(200, [...shares.values()].filter(s => s.recipientAccountId === account && s.state !== "revoked"));
        let m;
        if (path === "/blocks" && method === "GET") return json(200, [...blocks].filter(b => b.startsWith(`${account}>`)).map(b => ({ accountId: b.split(">")[1] })));
        if ((m = /^\/blocks\/([^/]+)$/.exec(path))) {
            if (method === "PUT") { blocks.add(`${account}>${m[1]}`); for (const [id, s] of shares) if (s.ownerAccountId === m[1] && s.recipientAccountId === account) shares.delete(id); return json(204, null); }
            return blocks.delete(`${account}>${m[1]}`) ? json(204, null) : json(404, {});
        }
        if ((m = /^\/shares\/received\/([^/]+)\/accept$/.exec(path))) { const s = shares.get(m[1]); if (s?.recipientAccountId !== account || s.state === "revoked") return json(404, {}); s.state = "accepted"; return json(204, null); }
        if ((m = /^\/shares\/received\/([^/]+)$/.exec(path))) { const s = shares.get(m[1]); if (s?.recipientAccountId !== account) return json(404, {}); shares.delete(m[1]); return json(204, null); }
        if ((m = /^\/shares\/([^/]+)$/.exec(path)) && method === "DELETE") { const s = shares.get(m[1]); if (s?.ownerAccountId !== account) return json(404, {}); s.state = "revoked"; return json(204, null); }
        return json(404, {});
    };
    return { handler, identities, shares, setQuotaFull: value => { quotaFull = value; } };
}

async function person(server, accountId, vaultKey = crypto.getRandomValues(new Uint8Array(32))) {
    const session = createBrowserVaultSession({ unlock: async () => vaultKey.slice(), setTimeout: () => 0, clearTimeout: () => {} });
    await session.unlock("synthetic", { vaultId: new Uint8Array(16) });
    const items = new Map();
    const storage = { getItem: key => items.get(key) ?? null, setItem: (key, value) => items.set(key, value), removeItem: key => items.delete(key) };
    const client = createSharingClient({ session, fetchImpl: server.handler(accountId), storage });
    assert.equal(await client.detect(), accountId);
    return { client, vaultKey, storage, items };
}

const credential = { name: "Synthetic site", username: "alice@example.test", password: "NOT-A-REAL-PASSWORD", url: "https://example.test", notes: "synthetic" };
const reject = async (promise, code) => assert.rejects(promise, error => error instanceof SharingClientError && error.code === code, code);

test("two accounts share a credential end to end, with explicit verification on both sides", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    assert.equal(await alice.client.ensureIdentity(), "ready");
    assert.equal(await bob.client.ensureIdentity(), "ready");

    const code = await bob.client.ownContactCode();
    const contact = await alice.client.lookupContact(code);
    assert.equal(contact.state, "unverified");
    assert.match(contact.safetyNumber, /^(\d{5} ){11}\d{5}$/);
    await reject(alice.client.shareCredential({ entry: credential, contact }), "contact-unverified");

    await alice.client.confirmContact(contact.identity);
    const { shareId } = await alice.client.shareCredential({ entry: credential, contact: await alice.client.lookupContact(code), expiresInDays: 7 });
    const wire = JSON.stringify([...server.shares.values()]);
    assert.equal(wire.includes("NOT-A-REAL-PASSWORD"), false, "o servidor nunca vê a credencial em claro");

    const [received] = await bob.client.listReceived();
    assert.equal(received.shareId, shareId);
    await reject(bob.client.open(received), "contact-unverified");
    const sender = await bob.client.lookupSender(ALICE);
    assert.equal(sender.safetyNumber, contact.safetyNumber, "as duas contas veem o mesmo número de segurança");
    await bob.client.confirmContact(sender.identity);
    const { notes, ...semNotas } = credential;
    assert.deepEqual(await bob.client.open(received), semNotas, "as notas não seguem sem pedido");
    assert.equal(await bob.client.accept(shareId), true);
    assert.equal((await alice.client.listSent())[0].state, "accepted");
});

test("a substituted or rotated identity is never trusted silently and blocks new shares", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity(); await bob.client.ensureIdentity();
    const code = await bob.client.ownContactCode();
    const contact = await alice.client.lookupContact(code);
    await alice.client.confirmContact(contact.identity);

    // O servidor (ou um atacante) passa a devolver outra identidade para a conta do Bob: o código antigo já não a autentica.
    const real = { ...server.identities.get(BOB) };
    const forgedServer = createFakeServer();
    const forged = await person(forgedServer, BOB); await forged.client.ensureIdentity();
    server.identities.set(BOB, { ...forgedServer.identities.get(BOB) });
    await reject(alice.client.lookupContact(code), "identity-mismatch");
    // Sem código (remetente de uma partilha), a chave nova aparece como "changed" porque a impressão digital fixada difere.
    assert.equal((await alice.client.lookupSender(BOB)).state, "changed");
    await reject(alice.client.shareCredential({ entry: credential, contact: await alice.client.lookupSender(BOB) }), "identity-changed");

    // Uma rotação legítima do Bob (versão 2) também exige nova verificação explícita.
    server.identities.set(BOB, real);
    await bob.client.rotateIdentity();
    assert.equal((await alice.client.lookupSender(BOB)).state, "changed");
    const rotated = await alice.client.lookupContact(await bob.client.ownContactCode());
    assert.equal(rotated.state, "changed");
    await alice.client.confirmContact(rotated.identity);
    await alice.client.shareCredential({ entry: credential, contact: await alice.client.lookupContact(await bob.client.ownContactCode()) });
});

test("revoked shares disappear for the recipient and rotating the owner's identity revokes sent shares", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity(); await bob.client.ensureIdentity();
    const code = await bob.client.ownContactCode();
    const contact = await alice.client.lookupContact(code); await alice.client.confirmContact(contact.identity);
    const { shareId } = await alice.client.shareCredential({ entry: credential, contact });
    assert.equal(await alice.client.revoke(shareId), true);
    assert.equal((await bob.client.listReceived()).length, 0);
    assert.equal(await bob.client.accept(shareId), false);
    assert.equal(await alice.client.revoke(randomGuid()), false, "revogar o que não é seu é neutro");

    const second = await alice.client.shareCredential({ entry: credential, contact: await alice.client.lookupContact(code) });
    await alice.client.rotateIdentity();
    assert.equal((await alice.client.listSent()).find(s => s.shareId === second.shareId).state, "revoked");
});

test("locking wipes the private keys and a different vault cannot recover the identity", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE);
    await alice.client.ensureIdentity();
    alice.client.wipe();
    assert.equal(alice.client.ready, false);
    await reject(alice.client.ownContactCode(), "identity-unavailable");
    await alice.client.detect();
    assert.equal(await alice.client.ensureIdentity(), "ready", "o mesmo cofre volta a recuperar a mesma identidade");

    const reinstall = await person(server, ALICE, alice.vaultKey);
    assert.equal(await reinstall.client.ensureIdentity(), "ready");
    const other = await person(server, ALICE);
    assert.equal(await other.client.ensureIdentity(), "unrecoverable", "outro cofre nunca substitui a identidade em silêncio");
    assert.equal(other.client.ready, false);
});

test("quota, tampering and self-sharing surface as precise, non-leaking errors", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity(); await bob.client.ensureIdentity();
    const code = await bob.client.ownContactCode();
    await reject(alice.client.lookupContact(await alice.client.ownContactCode()), "self");
    await reject(alice.client.lookupContact("pv1.garbage"), "invalid-code");
    await reject(alice.client.lookupContact(`pv1.${randomGuid()}.${"0".repeat(32)}`), "contact-unavailable");
    const contact = await alice.client.lookupContact(code); await alice.client.confirmContact(contact.identity);
    server.setQuotaFull(true);
    await reject(alice.client.shareCredential({ entry: credential, contact }), "storage-quota-exceeded");
    server.setQuotaFull(false);
    const { shareId } = await alice.client.shareCredential({ entry: credential, contact });
    const stored = server.shares.get(shareId);
    const flipped = Buffer.from(stored.payload, "base64"); flipped[0] ^= 1; stored.payload = flipped.toString("base64");
    const sender = await bob.client.lookupSender(ALICE); await bob.client.confirmContact(sender.identity);
    await reject(bob.client.open((await bob.client.listReceived())[0]), "share-invalid");
});

function randomGuid() { return crypto.randomUUID(); }

test("an expired share is never opened by the client, whatever the server returns", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity(); await bob.client.ensureIdentity();
    const contact = await alice.client.lookupContact(await bob.client.ownContactCode()); await alice.client.confirmContact(contact.identity);
    await alice.client.shareCredential({ entry: credential, contact, expiresInDays: 1 });
    const [received] = await bob.client.listReceived();
    await reject(bob.client.open({ ...received, expiresUtc: new Date(Date.now() - 1000).toISOString() }), "share-expired");
});

test("verification by pasting the sender's code accepts only the matching code", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity(); await bob.client.ensureIdentity();
    const aliceCode = await alice.client.ownContactCode();
    const bobCode = await bob.client.ownContactCode();
    await reject(bob.client.verifySenderByCode(ALICE, bobCode), "identity-mismatch");
    await reject(bob.client.verifySenderByCode(ALICE, "pv1.not-a-code"), "identity-mismatch");
    assert.equal((await bob.client.lookupSender(ALICE)).state, "unverified");
    assert.equal((await bob.client.verifySenderByCode(ALICE, aliceCode)).state, "verified");
});

test("blocking a sender removes pending invitations, hides the block from the sender and can be undone", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity(); await bob.client.ensureIdentity();
    const contact = await alice.client.lookupContact(await bob.client.ownContactCode()); await alice.client.confirmContact(contact.identity);
    await alice.client.shareCredential({ entry: credential, contact });
    assert.equal(await bob.client.blockSender(ALICE), true);
    assert.deepEqual(await bob.client.listBlocked(), [{ accountId: ALICE }]);
    assert.equal((await bob.client.listReceived()).length, 0);
    await reject(alice.client.shareCredential({ entry: credential, contact }), "recipient-unavailable");
    assert.equal(await bob.client.unblockSender(ALICE), true);
    assert.equal(await bob.client.unblockSender(ALICE), false);
    await alice.client.shareCredential({ entry: credential, contact });
});

test("rotating the recipient's identity declines the received shares made obsolete by the old keys", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity(); await bob.client.ensureIdentity();
    const contact = await alice.client.lookupContact(await bob.client.ownContactCode()); await alice.client.confirmContact(contact.identity);
    await alice.client.shareCredential({ entry: credential, contact });
    assert.equal((await bob.client.listReceived()).length, 1);
    await bob.client.rotateIdentity();
    assert.equal((await bob.client.listReceived()).length, 0, "a partilha com a chave antiga foi recusada");
});

test("notes travel only when the person asks for them", async () => {
    const server = createFakeServer();
    const alice = await person(server, ALICE), bob = await person(server, BOB);
    await alice.client.ensureIdentity();
    await bob.client.ensureIdentity();
    const contact = await alice.client.lookupContact(await bob.client.ownContactCode());
    await alice.client.confirmContact(contact.identity);
    await alice.client.shareCredential({ entry: credential, contact: await alice.client.lookupContact(await bob.client.ownContactCode()), includeNotes: true });
    await bob.client.confirmContact((await bob.client.lookupSender(ALICE)).identity);
    const [received] = await bob.client.listReceived();
    assert.deepEqual(await bob.client.open(received), credential);
});
