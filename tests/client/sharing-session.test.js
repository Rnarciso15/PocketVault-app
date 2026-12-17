// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Proteção das chaves privadas de partilha pela sessão do cofre (ADR-0100): bloqueio, expiração, outra conta e outro cofre.
import assert from "node:assert/strict";
import test from "node:test";
import { createBrowserVaultSession, BrowserVaultSessionError } from "../../src/PocketVault.BrowserCore/src/sessions/browser-vault-session.js";
import * as identityModule from "../../src/PocketVault.BrowserCore/src/sharing/sharing-identity.js";
import { deriveDocumentContentKey } from "../../src/PocketVault.BrowserCore/src/records/document-encryption.js";

const ACCOUNT = "11111111-2222-4333-8444-555555555555";
const OTHER = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
const header = { vaultId: new Uint8Array(16).fill(7) };
const pub = i => ({ accountId: i.accountId, signingPublicKey: i.signing.publicKey, encapsulationPublicKey: i.encapsulation.publicKey, keyVersion: i.keyVersion, selfSignature: i.selfSignature });

async function unlocked(vaultKey = crypto.getRandomValues(new Uint8Array(32)), options = {}) {
    const session = createBrowserVaultSession({ unlock: async () => vaultKey.slice(), setTimeout: () => 0, clearTimeout: () => {}, ...options });
    await session.unlock("synthetic", header);
    return session;
}

test("the identity survives only for the vault key that protected it, and the blob holds no readable key material", async () => {
    const vaultKey = crypto.getRandomValues(new Uint8Array(32));
    const identity = await identityModule.generateIdentity(ACCOUNT);
    const first = await unlocked(vaultKey);
    const blob = await first.protectSharingIdentity(identity);
    assert.equal(blob.length, identityModule.WRAPPED_IDENTITY_LENGTH);
    const text = Buffer.from(blob).toString("hex");
    assert.equal(text.includes(Buffer.from(identity.signing.privateKey).toString("hex")), false);
    assert.equal(text.includes(Buffer.from(identity.encapsulation.privateKey).toString("hex")), false);

    // Novo dispositivo / reinstalação / mudança de palavra-passe: o mesmo VEK desbloqueia a mesma identidade.
    const second = await unlocked(vaultKey);
    const restored = await second.recoverSharingIdentity(blob, pub(identity));
    assert.deepEqual(restored.signing.privateKey, identity.signing.privateKey);

    // Outro cofre (recuperação com material diferente) não abre o blob.
    const stranger = await unlocked();
    await assert.rejects(() => stranger.recoverSharingIdentity(blob, pub(identity)), BrowserVaultSessionError);
});

test("locking or expiring the session makes the private keys unreachable", async () => {
    let now = 1_000_000;
    const identity = await identityModule.generateIdentity(ACCOUNT);
    const session = await unlocked(undefined, { now: () => now, setTimeout: () => 0, clearTimeout: () => {} });
    const blob = await session.protectSharingIdentity(identity);
    now += 6 * 60_000;
    await assert.rejects(() => session.recoverSharingIdentity(blob, pub(identity)), BrowserVaultSessionError);
    await assert.rejects(() => session.protectSharingIdentity(identity), BrowserVaultSessionError);

    const locked = await unlocked();
    const own = await locked.protectSharingIdentity(identity);
    locked.lock();
    await assert.rejects(() => locked.recoverSharingIdentity(own, pub(identity)), BrowserVaultSessionError);
});

test("the wrap key is domain-separated from the document content keys and from other accounts", async () => {
    const raw = crypto.getRandomValues(new Uint8Array(32));
    const hkdf = () => crypto.subtle.importKey("raw", raw, "HKDF", false, ["deriveKey"]);
    const identity = await identityModule.generateIdentity(ACCOUNT);
    const wrapKey = await identityModule.deriveSharingWrapKey(await hkdf(), ACCOUNT);
    const blob = await identityModule.wrapIdentity(identity, wrapKey);

    // Uma chave de conteúdo de documento derivada do mesmo cofre nunca abre o blob (AAD e info diferentes).
    const contentKey = await deriveDocumentContentKey(await hkdf(), header.vaultId, new Uint8Array(16).fill(1), new Uint8Array(16).fill(2), new Uint8Array(32));
    await assert.rejects(() => identityModule.unwrapIdentity(blob, contentKey, pub(identity)), identityModule.SharingIdentityError);
    // Nem a chave de embrulho de outra conta.
    const otherKey = await identityModule.deriveSharingWrapKey(await hkdf(), OTHER);
    await assert.rejects(() => identityModule.unwrapIdentity(blob, otherKey, pub(identity)), identityModule.SharingIdentityError);
    // A mesma chave volta a derivar-se (determinística) e a CryptoKey não é extraível.
    assert.equal(wrapKey.extractable, false);
    const again = await identityModule.deriveSharingWrapKey(await hkdf(), ACCOUNT);
    assert.deepEqual((await identityModule.unwrapIdentity(blob, again, pub(identity))).signing.privateKey, identity.signing.privateKey);
});

test("a rotated identity (new key version) cannot be opened with the old blob metadata", async () => {
    const session = await unlocked();
    const v1 = await identityModule.generateIdentity(ACCOUNT, 1);
    const blob = await session.protectSharingIdentity(v1);
    const v2 = await identityModule.generateIdentity(ACCOUNT, 2);
    await assert.rejects(() => session.recoverSharingIdentity(blob, pub(v2)), BrowserVaultSessionError);
});
