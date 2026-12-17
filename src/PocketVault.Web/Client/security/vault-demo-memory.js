// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { guidToIdentifier, identifierToGuid } from "./vault-records-transport.js";
import { VaultSnapshotMissingError } from "./vault-snapshot-errors.js";

// Demo-only storage: it deliberately has no browser storage or network adapter.
export function createVolatileDemo() {
    const vaultId = crypto.randomUUID();
    let header = null;
    let revision = 0n;
    const records = new Map(["entries", "notes", "documents"].map(type => [type, new Map()]));
    const account = {
        async readVaultSession() { return { authenticated: true, requiresUpgrade: false }; },
        async readInitialVaultId() { return vaultId; },
        async initializeVaultHeader(value) { header = structuredClone(value); },
        async signOut() { header = null; for (const rows of records.values()) rows.clear(); }
    };
    const fetchSnapshot = async () => {
        if (!header) throw new VaultSnapshotMissingError();
        const rows = type => [...records.get(type).values()].map(row => ({
            [type === "entries" ? "entryId" : "noteId"]: guidToIdentifier(row.id), envelope: row.envelope
        }));
        return { version: 2, header, entries: rows("entries"), notes: rows("notes"), updatedUtc: null };
    };
    const client = type => ({
        async list() { return [...records.get(type).values()]; },
        async create(_vaultId, recordId, envelope) {
            const id = identifierToGuid(recordId);
            const rows = records.get(type);
            if (rows.has(id)) throw new Error("Demo record already exists.");
            const next = ++revision;
            rows.set(id, { id, recordId: recordId.slice(), revision: next, envelope: envelope.slice() });
            return { id, revision: next };
        },
        async update(_vaultId, recordId, expectedRevision, envelope) {
            const id = identifierToGuid(recordId);
            const rows = records.get(type);
            const current = rows.get(id);
            if (!current || current.revision !== expectedRevision) throw new Error("Demo record revision conflict.");
            const next = ++revision;
            rows.set(id, { id, recordId: recordId.slice(), revision: next, envelope: envelope.slice() });
            return { id, revision: next };
        },
        async remove(_vaultId, recordId, expectedRevision) {
            const id = identifierToGuid(recordId);
            const rows = records.get(type);
            const current = rows.get(id);
            if (!current || current.revision !== expectedRevision) throw new Error("Demo record revision conflict.");
            rows.delete(id);
        }
    });
    return {
        account, fetchSnapshot,
        entriesClient: client("entries"), notesClient: client("notes"), documentsClient: client("documents"),
        documentContentClient: { async list() { return []; } },
        async uploadDocument() { throw new Error("Documents are unavailable in the temporary demo."); },
        async downloadDocument() { throw new Error("Documents are unavailable in the temporary demo."); },
        async dispose() { await account.signOut(); }
    };
}
