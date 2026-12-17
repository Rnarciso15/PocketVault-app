// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { VaultSnapshotMissingError } from "../../src/PocketVault.Web/Client/security/vault-snapshot-errors.js";

test("missing snapshot has a stable typed identity and sanitized message", () => {
    const error = new VaultSnapshotMissingError();
    assert.equal(error.name, "VaultSnapshotMissingError");
    assert.equal(error.message, "Vault snapshot is missing.");
    assert.ok(error instanceof Error);
});
