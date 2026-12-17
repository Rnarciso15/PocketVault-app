// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export async function inspectLocalVaultSnapshot(fetchSnapshot, isSnapshotMissing) {
    try {
        await fetchSnapshot();
        return "existing";
    } catch (error) {
        if (isSnapshotMissing(error)) return "empty";
        throw error;
    }
}
