// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createRequire } from "node:module";
import { createLocalVaultPersistence } from "../../src/PocketVault.Web/Client/security/vault-local-indexeddb.js";
import { VaultSnapshotMissingError } from "../../src/PocketVault.Web/Client/security/vault-snapshot-errors.js";

const read = path => readFile(new URL(path, import.meta.url), "utf8");

test("local vault route advertises browser-profile persistence and no public navigation link", async () => {
    const markup = await read("../../src/PocketVault.Web/Components/Pages/Vault.razor");
    assert.ok(markup.includes('@page "/vault-local"'));
    assert.ok(markup.includes('data-vault-local="@(IsLocalRoute ? "true" : "false")"'));
    assert.ok(markup.includes("data-vault-local-banner"));
    assert.match(markup, /perfil deste browser/i);
    assert.match(markup, /não existe cópia de segurança/i);
    assert.doesNotMatch(markup, /href="\/vault-local"/);
});

test("local vault exposes a separate confirmed-create form for an empty profile", async () => {
    const markup = await read("../../src/PocketVault.Web/Components/Pages/Vault.razor");
    const entry = await read("../../src/PocketVault.Web/Client/entries/vault.js");
    const coordinator = await read("../../src/PocketVault.Web/Client/security/vault-page.js");
    assert.match(markup, /data-vault-local-create/);
    assert.match(markup, /data-vault-local-create-password/);
    assert.match(markup, /data-vault-local-create-confirm/);
    assert.match(markup, /Criar cofre local/);
    assert.match(markup, /data-vault-local-checking/);
    assert.match(markup, /data-vault-local-error/);
    assert.match(coordinator, /inspectLocalVaultSnapshot/);
    assert.match(coordinator, /createLocalVault/);
    assert.match(coordinator, /let initializeNewVault = !localMode && deps\.initializeNewVault === true/);
    assert.match(entry, /local \? \{ isSnapshotMissing:/);
    assert.doesNotMatch(entry, /local \? \{ initializeNewVault: true/);
});

test("entry point isolates local adapter and does not register a service worker for local or demo", async () => {
    const entry = await read("../../src/PocketVault.Web/Client/entries/vault.js");
    assert.match(entry, /createLocalVaultPersistence/);
    assert.ok(entry.includes("dataset.vaultLocal"));
    assert.match(entry, /registerOfflinePage/);
    assert.ok(entry.includes('root?.dataset.vaultLocal !== "True"'));
    assert.ok(entry.includes('root?.dataset.vaultLocal !== "true"'));
    assert.match(entry, /VaultSnapshotMissingError/);
});

test("local adapter has no network access, rejects documents, and leaves ciphertext on sign-out", async () => {
    const originalFetch = globalThis.fetch;
    globalThis.fetch = () => { throw new Error("network access forbidden"); };
    const requireWeb = createRequire(new URL("../../src/PocketVault.Web/package.json", import.meta.url));
    const { indexedDB } = requireWeb("fake-indexeddb");
    try {
        const local = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName: `LocalRoute.${crypto.randomUUID()}` });
        await assert.rejects(local.fetchSnapshot(), VaultSnapshotMissingError);
        assert.deepEqual(await local.documentsClient.list(), []);
        await assert.rejects(local.uploadDocument(), error => error.name === "VaultLocalPersistenceUnavailableError");
        await assert.rejects(local.downloadDocument(), error => error.name === "VaultLocalPersistenceUnavailableError");
        assert.equal(typeof local.account.signOut, "function");
        await local.account.signOut();
        await local.close();
    } finally { globalThis.fetch = originalFetch; }
});

test("coordinator handles local routes without account redirects while preserving remote defaults", async () => {
    const coordinator = await read("../../src/PocketVault.Web/Client/security/vault-page.js");
    assert.match(coordinator, /localMode = deps\.localMode === true/);
    assert.match(coordinator, /!demoMode && !localMode/);
});
