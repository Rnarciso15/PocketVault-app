// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import fs from "node:fs/promises";
import path from "node:path";
import { webcrypto } from "node:crypto";
import { fileURLToPath } from "node:url";
import { createBrowserVaultSession as createCoreSession } from "../../src/PocketVault.BrowserCore/src/sessions/browser-vault-session.js";
import { createBrowserVaultSession as createWebSession } from "../../src/PocketVault.Web/Client/security/browser-vault-session.js";
import { unlockVaultInBrowser as unlockCoreVault } from "../../src/PocketVault.BrowserCore/src/sessions/browser-unlock.js";
import { unlockVaultInBrowser as unlockWebVault } from "../../src/PocketVault.Web/Client/security/browser-unlock.js";
import { deriveMasterKey } from "../../src/PocketVault.Web/Client/security/argon2id-loader.js";

if (!globalThis.crypto) {
    globalThis.crypto = webcrypto;
}

const hex = value => Uint8Array.from(value.match(/.{2}/g), byte => Number.parseInt(byte, 16));
const bytesEqual = (left, right) => left.length === right.length && left.every((byte, index) => byte === right[index]);
const VEK = hex("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
const ENTRY_ID = hex("112233445566778899AABBCCDDEEFF00");
const HEADER = Object.freeze({
    vaultId: hex("00112233445566778899AABBCCDDEEFF"),
    vaultKeyId: hex("102132435465768798A9BACBDCEDFE0F")
});
const ENTRY = Object.freeze({
    id: "11223344-5566-7788-99aa-bbccddeeff00",
    name: "Browser interoperability",
    username: "synthetic@example.test",
    password: "Synthetic-Password-123!",
    url: "https://example.test",
    notes: "Synthetic Web and BrowserCore fixture",
    category: "Interop",
    tags: Object.freeze(["browser", "synthetic"]),
    isFavorite: true
});

function session(createSession) {
    return createSession({
        timeoutMinutes: 1,
        now: () => 0,
        setTimeout: () => 1,
        clearTimeout: () => {},
        unlock: async () => VEK.slice(),
        document: null,
        window: null
    });
}

async function webEncrypt_extensionCoreDecrypt() {
    const web = session(createWebSession);
    const extensionCore = session(createCoreSession);
    let envelope = null;
    try {
        await web.unlock("synthetic-only", HEADER);
        await extensionCore.unlock("synthetic-only", HEADER);
        envelope = await web.encryptEntry(ENTRY_ID, ENTRY);
        const decoded = await extensionCore.decryptEntry(ENTRY_ID, envelope);
        const matchesFixture = Object.keys(ENTRY).every(key =>
            key === "tags"
                ? decoded[key].length === ENTRY[key].length && decoded[key].every((tag, index) => tag === ENTRY[key][index])
                : decoded[key] === ENTRY[key]);
        assert.equal(matchesFixture, true, "decoded entry matches the synthetic fixture");
    } finally {
        web.dispose();
        extensionCore.dispose();
        envelope?.fill(0);
    }
}

async function extensionCoreEncrypt_webDecrypt() {
    const extensionCore = session(createCoreSession);
    const web = session(createWebSession);
    let envelope = null;
    try {
        await extensionCore.unlock("synthetic-only", HEADER);
        await web.unlock("synthetic-only", HEADER);
        envelope = await extensionCore.encryptEntry(ENTRY_ID, ENTRY);
        const decoded = await web.decryptEntry(ENTRY_ID, envelope);
        const matchesFixture = Object.keys(ENTRY).every(key =>
            key === "tags"
                ? decoded[key].length === ENTRY[key].length && decoded[key].every((tag, index) => tag === ENTRY[key][index])
                : decoded[key] === ENTRY[key]);
        assert.equal(matchesFixture, true, "decoded entry matches the synthetic fixture");
    } finally {
        extensionCore.dispose();
        web.dispose();
        envelope?.fill(0);
    }
}

async function webAndCoreUnlock_frozenHeaderContract() {
    const securityRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../src/PocketVault.Web/wwwroot/security");
    const originalFetch = globalThis.fetch;
    const password = "Pásswörd-€-synthetic";
    const expectedVek = hex("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
    const header = {
        formatVersion: 2,
        schemaVersion: 1,
        vaultId: hex("00112233445566778899AABBCCDDEEFF"),
        kdfAlgorithm: 1,
        kdfParameters: { memoryKiB: 256 * 1024, iterations: 3, parallelism: 4 },
        salt: hex("000102030405060708090A0B0C0D0E0F"),
        vaultKeyId: hex("102132435465768798A9BACBDCEDFE0F"),
        wrappedVaultKey: hex(
            "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
            "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
            "00112233445566778899AABBCCDDEEFF" +
            "404142434445464748494A4B" +
            "2FE745EB383388FB1C4F5557459357C699AB29F575EE6B1176389C0038457C2B" +
            "F744CD077DECC7A248453DBAC0057FF0"
        )
    };
    let webVek = null;
    let coreVek = null;
    globalThis.fetch = async resource => {
        const url = typeof resource === "string" ? resource : resource.url;
        const prefix = "/security/";
        if (!url.startsWith(prefix)) {
            throw new Error("Unexpected resource in frozen unlock test.");
        }
        const bytes = await fs.readFile(path.join(securityRoot, url.slice(prefix.length)));
        return new Response(bytes, { status: 200 });
    };
    try {
        webVek = await unlockWebVault(password, header);
        coreVek = await unlockCoreVault(password, header, deriveMasterKey);
        const webMatchesFrozen = bytesEqual(webVek, expectedVek);
        const coreMatchesFrozen = bytesEqual(coreVek, expectedVek);
        assert.equal(webMatchesFrozen, true, "Web unlock matches the frozen Desktop VEK vector");
        assert.equal(coreMatchesFrozen, true, "BrowserCore unlock matches the frozen Desktop VEK vector");
    } finally {
        header.vaultId.fill(0);
        header.salt.fill(0);
        header.vaultKeyId.fill(0);
        header.wrappedVaultKey.fill(0);
        expectedVek.fill(0);
        webVek?.fill(0);
        coreVek?.fill(0);
        globalThis.fetch = originalFetch;
    }
}

try {
    await webEncrypt_extensionCoreDecrypt();
    await extensionCoreEncrypt_webDecrypt();
    await webAndCoreUnlock_frozenHeaderContract();
    console.log("PASS: Web adapter and canonical BrowserCore exchange entry envelopes in both directions and unlock the frozen header vector (synthetic fixture).");
} finally {
    VEK.fill(0);
    ENTRY_ID.fill(0);
    HEADER.vaultId.fill(0);
    HEADER.vaultKeyId.fill(0);
}
