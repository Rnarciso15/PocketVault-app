// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { createVolatileDemo } from "../../src/PocketVault.Web/Client/security/vault-demo-memory.js";
import { VaultSnapshotMissingError } from "../../src/PocketVault.Web/Client/security/vault-snapshot-errors.js";
import { readFile } from "node:fs/promises";

test("demo snapshot and records stay in memory and preserve encrypted-envelope CRUD", async () => {
    const originalFetch = globalThis.fetch;
    globalThis.fetch = () => { throw new Error("demo must never use network"); };
    try {
        const demo = createVolatileDemo();
        await assert.rejects(demo.fetchSnapshot(), error => error instanceof VaultSnapshotMissingError);
        const header = { vaultId: new Uint8Array(16).fill(1), vaultKeyId: new Uint8Array(16).fill(2), salt: new Uint8Array(16).fill(3), wrappedVaultKey: new Uint8Array(48).fill(4) };
        await demo.account.initializeVaultHeader(header);
        const snapshot = await demo.fetchSnapshot();
        assert.notEqual(snapshot.header, header);
        assert.deepEqual(snapshot.header, header);
        for (const field of ["vaultId", "vaultKeyId", "salt", "wrappedVaultKey"]) {
            header[field].fill(0);
            assert.ok(snapshot.header[field].some(value => value !== 0), "a limpeza do chamador não apaga o cabeçalho cifrado da demonstração");
        }
        assert.deepEqual(snapshot.entries, []);

        const id = new Uint8Array(16).fill(7);
        const envelope = new Uint8Array([1, 2, 3, 4]);
        const created = await demo.entriesClient.create(header.vaultId, id, envelope);
        envelope.fill(0);
        const rows = await demo.entriesClient.list(header.vaultId);
        assert.equal(rows[0].id, created.id);
        assert.deepEqual([...rows[0].envelope], [1, 2, 3, 4]);
        assert.equal(typeof rows[0].revision, "bigint");
        await demo.entriesClient.update(header.vaultId, id, created.revision, new Uint8Array([5]));
        await assert.rejects(demo.entriesClient.remove(header.vaultId, id, created.revision));
        const current = (await demo.entriesClient.list(header.vaultId))[0];
        await demo.entriesClient.remove(header.vaultId, id, current.revision);
        assert.deepEqual(await demo.entriesClient.list(header.vaultId), []);
        await demo.dispose();
    } finally { globalThis.fetch = originalFetch; }
});

test("demo adapter exposes no persistent browser storage adapter", () => {
    const demo = createVolatileDemo();
    assert.equal("localStorage" in demo, false);
    assert.equal("indexedDB" in demo, false);
});

test("vault page remains graphite without a theme toggle", async () => {
    const markup = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    const tokens = await readFile(new URL("../../src/PocketVault.Web/wwwroot/tokens.css", import.meta.url), "utf8");
    const entry = await readFile(new URL("../../src/PocketVault.Web/Client/entries/vault.js", import.meta.url), "utf8");
    const coordinator = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.doesNotMatch(markup, /data-vault-theme-toggle/);
    assert.doesNotMatch(tokens, /\.pv-page\[data-vault-theme="light"\]/);
    assert.doesNotMatch(entry, /bindThemePreference/);
    assert.match(entry, /if \(root\?\.dataset\.vaultDemo !== "True".*registerOfflinePage/);
    assert.match(coordinator, /locked\("", false\);\s*if \(demoMode\) initializeNewVault = true;/);
});
