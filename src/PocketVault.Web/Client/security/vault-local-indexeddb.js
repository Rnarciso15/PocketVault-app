// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { prepareVaultHeaderForUnlock } from "@pocketvault/browser-core/headers/vault-header";
import { guidToIdentifier, identifierToGuid } from "./vault-records-transport.js";
import { VaultSnapshotMissingError } from "./vault-snapshot-errors.js";
import {
    VaultLocalPersistenceConflictError,
    VaultLocalPersistenceCorruptError,
    VaultLocalPersistenceQuotaError,
    VaultLocalPersistenceUnavailableError
} from "./vault-local-persistence-errors.js";

const DATABASE_VERSION = 1;
const STORES = ["records", "vault"];
const MAX_REVISION = 1n << 62n;
const MAX_ENTRY_ENVELOPE_BYTES = (1024 * 1024) + 128;
const MAX_NOTE_ENVELOPE_BYTES = (512 * 1024) + 128;
const TYPES = new Set(["entries", "notes"]);
const envelopeLimit = type => type === "notes" ? MAX_NOTE_ENVELOPE_BYTES : MAX_ENTRY_ENVELOPE_BYTES;

function unavailable() { return new VaultLocalPersistenceUnavailableError(); }
function corrupt() { return new VaultLocalPersistenceCorruptError(); }

function classify(error) {
    if (error instanceof VaultSnapshotMissingError) return error;
    if (error instanceof Error && error.name.startsWith("VaultLocalPersistence")) return error;
    if (error?.name === "QuotaExceededError") return new VaultLocalPersistenceQuotaError();
    if (error?.name === "VersionError") return corrupt();
    return unavailable();
}

function requireRecord(record) {
    if (!record || typeof record !== "object" || Array.isArray(record) ||
        Object.keys(record).length !== 4 || !TYPES.has(record.type) ||
        typeof record.id !== "string" || typeof record.revision !== "bigint" ||
        record.revision < 1n || record.revision > MAX_REVISION ||
        !(record.envelope instanceof Uint8Array) || record.envelope.length < 1 || record.envelope.length > envelopeLimit(record.type)) throw corrupt();
    try { if (identifierToGuid(guidToIdentifier(record.id)) !== record.id) throw corrupt(); }
    catch { throw corrupt(); }
    return record;
}

function requireHeader(header) {
    try { prepareVaultHeaderForUnlock(header); }
    catch { throw corrupt(); }
    return header;
}

function nextRevision(previous = 0n) {
    const bytes = new Uint8Array(8);
    let candidate;
    do {
        crypto.getRandomValues(bytes);
        let raw = 0n;
        for (const byte of bytes) raw = (raw << 8n) | BigInt(byte);
        candidate = (raw & (MAX_REVISION - 1n)) + 1n;
    } while (candidate === previous);
    bytes.fill(0);
    return candidate;
}

export function createLocalVaultPersistence({ indexedDBFactory = globalThis.indexedDB, databaseName = "PocketVault.LocalVault" } = {}) {
    let initialVaultId = null;
    let closed = false;

    function open() {
        if (closed || !indexedDBFactory || typeof indexedDBFactory.open !== "function") return Promise.reject(unavailable());
        return new Promise((resolve, reject) => {
            let request;
            try { request = indexedDBFactory.open(databaseName, DATABASE_VERSION); }
            catch { reject(unavailable()); return; }
            request.onupgradeneeded = event => {
                const db = request.result;
                if (event.oldVersion !== 0 || event.newVersion !== DATABASE_VERSION) {
                    try { request.transaction.abort(); } catch { /* the open request will reject */ }
                    return;
                }
                db.createObjectStore("vault", { keyPath: "key" });
                db.createObjectStore("records", { keyPath: ["type", "id"] });
            };
            request.onerror = () => reject(request.error?.name === "VersionError" ? corrupt() : classify(request.error));
            request.onsuccess = () => {
                const db = request.result;
                const names = [...db.objectStoreNames].sort();
                let valid = db.version === DATABASE_VERSION && names.length === STORES.length && names.every((name, index) => name === STORES[index]);
                if (valid) {
                    try {
                        const tx = db.transaction(STORES, "readonly");
                        const vault = tx.objectStore("vault"), records = tx.objectStore("records");
                        valid = vault.keyPath === "key" && records.keyPath?.length === 2 && records.keyPath[0] === "type" && records.keyPath[1] === "id" &&
                            vault.indexNames.length === 0 && records.indexNames.length === 0;
                    } catch { valid = false; }
                }
                if (!valid) { db.close(); reject(corrupt()); return; }
                db.onversionchange = () => db.close();
                resolve(db);
            };
        });
    }

    async function transact(stores, mode, build) {
        const db = await open();
        return new Promise((resolve, reject) => {
            let tx, result, failure = null;
            try { tx = db.transaction(stores, mode); }
            catch (error) { db.close(); reject(classify(error)); return; }
            const failTx = error => {
                if (failure) return;
                failure = error instanceof Error && error.name.startsWith("VaultLocalPersistence") ? error : classify(error);
                try { tx.abort(); } catch { reject(failure); db.close(); }
            };
            tx.oncomplete = () => { db.close(); resolve(result); };
            tx.onabort = () => { db.close(); reject(failure ?? classify(tx.error)); };
            tx.onerror = () => { /* onabort classifies the final transaction error */ };
            try { build(tx, value => { result = value; }, failTx); }
            catch (error) { failTx(error); }
        });
    }

    function readHeader(tx, done, fail) {
        const request = tx.objectStore("vault").get("header");
        request.onsuccess = () => {
            const row = request.result;
            if (row === undefined) { done(null); return; }
            if (!row || Object.keys(row).length !== 2 || row.key !== "header") { fail(corrupt()); return; }
            try { done(requireHeader(row.header)); } catch (error) { fail(error); }
        };
    }

    function requireVault(header, vaultId) {
        if (!header || !(vaultId instanceof Uint8Array) || vaultId.length !== 16 ||
            header.vaultId.length !== vaultId.length || header.vaultId.some((byte, index) => byte !== vaultId[index])) throw corrupt();
    }

    const account = {
        async readVaultSession() { return { authenticated: true, requiresUpgrade: false }; },
        async readInitialVaultId() { initialVaultId ??= crypto.randomUUID(); return initialVaultId; },
        async initializeVaultHeader(header) {
            requireHeader(header);
            const expectedId = initialVaultId;
            if (expectedId !== null && identifierToGuid(header.vaultId) !== expectedId) throw corrupt();
            await transact(["vault"], "readwrite", (tx, done, fail) => {
                const request = tx.objectStore("vault").add({ key: "header", header: structuredClone(header) });
                request.onsuccess = () => done(undefined);
                request.onerror = event => {
                    event.preventDefault();
                    fail(request.error?.name === "ConstraintError" ? corrupt() : classify(request.error));
                };
            });
        },
        async signOut() { /* lock is in-memory; local ciphertext is intentionally retained */ }
    };

    async function fetchSnapshot() {
        return transact(STORES, "readonly", (tx, done, fail) => {
            let header, rows;
            const finish = () => {
                if (header === undefined || rows === undefined) return;
                if (!header) {
                    if (rows.length === 0) { fail(new VaultSnapshotMissingError()); return; }
                    fail(corrupt()); return;
                }
                try {
                    const records = rows.map(requireRecord);
                    done({ version: 2, header, entries: records.filter(row => row.type === "entries").map(row => ({ entryId: guidToIdentifier(row.id), envelope: row.envelope.slice() })),
                        notes: records.filter(row => row.type === "notes").map(row => ({ noteId: guidToIdentifier(row.id), envelope: row.envelope.slice() })), updatedUtc: null });
                } catch (error) { fail(error); }
            };
            readHeader(tx, value => { header = value; finish(); }, fail);
            const request = tx.objectStore("records").getAll();
            request.onsuccess = () => { rows = request.result; finish(); };
        });
    }

    function client(type) {
        const keyFor = id => ({ type, id: identifierToGuid(id) });
        return {
            async list(vaultId) {
                return transact(STORES, "readonly", (tx, done, fail) => {
                    let header, rows;
                    const finish = () => {
                        if (header === undefined || rows === undefined) return;
                        try {
                            requireVault(header, vaultId);
                            done(rows.map(requireRecord).filter(row => row.type === type).map(row => ({ id: row.id, recordId: guidToIdentifier(row.id), revision: row.revision, envelope: row.envelope.slice() })));
                        } catch (error) { fail(error); }
                    };
                    readHeader(tx, value => { header = value; finish(); }, fail);
                    const request = tx.objectStore("records").getAll();
                    request.onsuccess = () => { rows = request.result; finish(); };
                });
            },
            async create(vaultId, recordId, envelope) {
                const key = keyFor(recordId);
                if (!(envelope instanceof Uint8Array) || envelope.length < 1 || envelope.length > envelopeLimit(type)) throw corrupt();
                const revision = nextRevision();
                return transact(STORES, "readwrite", (tx, done, fail) => {
                    readHeader(tx, header => {
                        try { requireVault(header, vaultId); } catch (error) { fail(error); return; }
                        const records = tx.objectStore("records"), request = records.get([type, key.id]);
                        request.onsuccess = () => {
                            if (request.result !== undefined) { fail(new VaultLocalPersistenceConflictError()); return; }
                            const add = records.add({ ...key, revision, envelope: envelope.slice() });
                            add.onsuccess = () => done({ id: key.id, revision });
                            add.onerror = event => {
                                event.preventDefault();
                                fail(add.error?.name === "ConstraintError" ? new VaultLocalPersistenceConflictError() : classify(add.error));
                            };
                        };
                    }, fail);
                });
            },
            async update(vaultId, recordId, expectedRevision, envelope) {
                const key = keyFor(recordId);
                if (typeof expectedRevision !== "bigint" || expectedRevision < 1n || expectedRevision > MAX_REVISION || !(envelope instanceof Uint8Array) || envelope.length < 1 || envelope.length > envelopeLimit(type)) throw corrupt();
                const revision = nextRevision(expectedRevision);
                return transact(STORES, "readwrite", (tx, done, fail) => {
                    readHeader(tx, header => {
                        try { requireVault(header, vaultId); } catch (error) { fail(error); return; }
                        const records = tx.objectStore("records"), request = records.get([type, key.id]);
                        request.onsuccess = () => {
                            if (request.result === undefined) { fail(new VaultLocalPersistenceConflictError()); return; }
                            try { const current = requireRecord(request.result); if (current.revision !== expectedRevision) throw new VaultLocalPersistenceConflictError(); }
                            catch (error) { fail(error); return; }
                            const put = records.put({ ...key, revision, envelope: envelope.slice() });
                            put.onsuccess = () => done({ id: key.id, revision });
                        };
                    }, fail);
                });
            },
            async remove(vaultId, recordId, expectedRevision) {
                const key = keyFor(recordId);
                if (typeof expectedRevision !== "bigint" || expectedRevision < 1n || expectedRevision > MAX_REVISION) throw corrupt();
                return transact(STORES, "readwrite", (tx, done, fail) => {
                    readHeader(tx, header => {
                        try { requireVault(header, vaultId); } catch (error) { fail(error); return; }
                        const records = tx.objectStore("records"), request = records.get([type, key.id]);
                        request.onsuccess = () => {
                            if (request.result === undefined) { fail(new VaultLocalPersistenceConflictError()); return; }
                            try { const current = requireRecord(request.result); if (current.revision !== expectedRevision) throw new VaultLocalPersistenceConflictError(); }
                            catch (error) { fail(error); return; }
                            const deletion = records.delete([type, key.id]);
                            deletion.onsuccess = () => done(undefined);
                        };
                    }, fail);
                });
            }
        };
    }

    const unavailableFeature = async () => { throw unavailable(); };
    return {
        account, fetchSnapshot, entriesClient: client("entries"), notesClient: client("notes"),
        documentsClient: { async list() { return []; } }, documentContentClient: { async list() { return []; } },
        uploadDocument: unavailableFeature, downloadDocument: unavailableFeature,
        async close() { closed = true; }
    };
}
