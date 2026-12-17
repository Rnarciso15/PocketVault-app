// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import {
    BrowserEncryptedReplicaError,
    fetchEncryptedVaultEntries,
    fetchEncryptedVaultHeader,
    fetchEncryptedVaultSnapshot
} from "../../src/PocketVault.Web/Client/security/encrypted-vault-replica-transport.js";

function base64Url(bytes) {
    return Buffer.from(bytes).toString("base64url");
}

const identifier = base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 1));
const payloads = {
    "/api/vault/header": {
        formatVersion: 2,
        schemaVersion: 1,
        vaultId: identifier,
        kdfAlgorithm: 1,
        kdfMemoryKiB: 256 * 1024,
        kdfIterations: 3,
        kdfParallelism: 4,
        salt: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 17)),
        vaultKeyId: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 33)),
        wrappedVaultKey: base64Url(Uint8Array.of(1, 2, 3, 4))
    },
    "/api/vault/entries": [{
        entryId: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 49)),
        envelope: base64Url(Uint8Array.of(5, 6, 7, 8))
    }],
    "/api/vault/replica": {
        version: 2,
        header: {
            formatVersion: 2,
            schemaVersion: 1,
            vaultId: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 1)),
            kdfAlgorithm: 1,
            kdfMemoryKiB: 256 * 1024,
            kdfIterations: 3,
            kdfParallelism: 4,
            salt: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 17)),
            vaultKeyId: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 33)),
            wrappedVaultKey: base64Url(Uint8Array.of(1, 2, 3, 4))
        },
        entries: [{
            entryId: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 49)),
            envelope: base64Url(Uint8Array.of(5, 6, 7, 8))
        }],
        notes: [{
            noteId: base64Url(Uint8Array.from({ length: 16 }, (_, index) => index + 65)),
            envelope: base64Url(Uint8Array.of(9, 10, 11, 12))
        }]
    }
};

const requests = [];
const syntheticFetch = async (path, options) => {
    requests.push({ path, options });
    return { ok: true, json: async () => payloads[path] };
};

const header = await fetchEncryptedVaultHeader(syntheticFetch);
const entries = await fetchEncryptedVaultEntries(syntheticFetch);
const snapshot = await fetchEncryptedVaultSnapshot(syntheticFetch);

assert.equal(header.vaultId.length, 16);
assert.equal(header.kdfParameters.memoryKiB, 256 * 1024);
assert.equal(entries.length, 1);
assert.equal(entries[0].envelope[0], 5);
assert.equal(snapshot.version, 2);
assert.equal(snapshot.entries.length, 1);
assert.equal(snapshot.notes.length, 1);
assert.equal(snapshot.notes[0].envelope[0], 9);
assert.deepEqual(requests, [
    { path: "/api/vault/header", options: { method: "GET", cache: "no-store", credentials: "same-origin" } },
    { path: "/api/vault/entries", options: { method: "GET", cache: "no-store", credentials: "same-origin" } },
    { path: "/api/vault/replica", options: { method: "GET", cache: "no-store", credentials: "same-origin" } }
]);

const v1 = await fetchEncryptedVaultSnapshot(async () => ({
    ok: true,
    json: async () => ({
        version: 1,
        header: payloads["/api/vault/replica"].header,
        entries: payloads["/api/vault/replica"].entries
    })
}));
assert.equal(v1.version, 1);
assert.deepEqual(v1.notes, []);

await assert.rejects(
    () => fetchEncryptedVaultSnapshot(async () => ({
        ok: true,
        json: async () => ({ ...payloads["/api/vault/replica"], revision: 1 })
    })),
    BrowserEncryptedReplicaError
);

await assert.rejects(
    () => fetchEncryptedVaultSnapshot(async () => ({
        ok: true,
        json: async () => {
            const { notes, ...missingNotes } = payloads["/api/vault/replica"];
            return missingNotes;
        }
    })),
    BrowserEncryptedReplicaError
);

await assert.rejects(
    () => fetchEncryptedVaultHeader(async () => ({
        ok: true,
        json: async () => ({ ...payloads["/api/vault/header"], salt: "AQ==" })
    })),
    BrowserEncryptedReplicaError
);

// The age of the copy comes from Last-Modified, not from the body, and is null when it is missing or unusable.
{
    const respond = headers => async () => ({ ok: true, headers: { get: name => headers[name] ?? null }, json: async () => payloads["/api/vault/replica"] });
    const dated = await fetchEncryptedVaultSnapshot(respond({ "Last-Modified": "Wed, 23 Sep 2026 12:00:00 GMT" }));
    assert.equal(dated.updatedUtc, Date.UTC(2026, 8, 23, 12));
    assert.equal((await fetchEncryptedVaultSnapshot(respond({}))).updatedUtc, null, "no header, no date");
    assert.equal((await fetchEncryptedVaultSnapshot(respond({ "Last-Modified": "not a date" }))).updatedUtc, null, "an unusable header is no date");
    const bare = await fetchEncryptedVaultSnapshot(async () => ({ ok: true, json: async () => payloads["/api/vault/replica"] }));
    assert.equal(bare.updatedUtc, null, "a response without headers still parses");
}

// A 401 is the account session ending; anything else that is not ok is only "unavailable".
await assert.rejects(
    () => fetchEncryptedVaultSnapshot(async () => ({ ok: false, status: 401 })),
    error => error.name === "VaultRecordSessionError" && !(error instanceof BrowserEncryptedReplicaError)
);
for (const status of [404, 500, 503]) {
    await assert.rejects(
        () => fetchEncryptedVaultSnapshot(async () => ({ ok: false, status })),
        BrowserEncryptedReplicaError
    );
}

const transportSource = await readFile(
    new URL("../../src/PocketVault.Web/Client/security/encrypted-vault-replica-transport.js", import.meta.url),
    "utf8"
);
assert.doesNotMatch(transportSource, /localStorage|sessionStorage|indexedDB|caches\.|console\./);

console.log("Encrypted vault replica transport tests passed.");
