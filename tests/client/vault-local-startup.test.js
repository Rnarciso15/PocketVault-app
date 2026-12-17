// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { inspectLocalVaultSnapshot } from "../../src/PocketVault.Web/Client/security/vault-local-startup.js";
import { VaultSnapshotMissingError } from "../../src/PocketVault.Web/Client/security/vault-snapshot-errors.js";
import { VaultLocalPersistenceCorruptError, VaultLocalPersistenceUnavailableError } from "../../src/PocketVault.Web/Client/security/vault-local-persistence-errors.js";

test("distinguishes an empty local store from a valid existing snapshot", async () => {
    assert.equal(await inspectLocalVaultSnapshot(async () => { throw new VaultSnapshotMissingError(); }, error => error instanceof VaultSnapshotMissingError), "empty");
    assert.equal(await inspectLocalVaultSnapshot(async () => ({ header: { valid: true } }), error => error instanceof VaultSnapshotMissingError), "existing");
});

test("invalid or inaccessible storage stays an error and is never classified as empty", async () => {
    for (const error of [new VaultLocalPersistenceCorruptError(), new VaultLocalPersistenceUnavailableError()]) {
        await assert.rejects(inspectLocalVaultSnapshot(async () => { throw error; }, candidate => candidate instanceof VaultSnapshotMissingError), error.constructor);
    }
});
