// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export class VaultSnapshotMissingError extends Error {
    constructor() {
        super("Vault snapshot is missing.");
        this.name = "VaultSnapshotMissingError";
    }
}
