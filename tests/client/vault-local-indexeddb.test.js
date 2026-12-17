// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { createLocalVaultPersistence } from "../../src/PocketVault.Web/Client/security/vault-local-indexeddb.js";
import { VaultSnapshotMissingError } from "../../src/PocketVault.Web/Client/security/vault-snapshot-errors.js";
import { VaultLocalPersistenceCorruptError, VaultLocalPersistenceConflictError } from "../../src/PocketVault.Web/Client/security/vault-local-persistence-errors.js";
import { createInitialVaultHeader, prepareVaultHeaderForUnlock } from "../../src/PocketVault.BrowserCore/src/headers/vault-header.js";
import { unwrapVaultKey } from "../../src/PocketVault.BrowserCore/src/keys/wrapped-vault-key.js";
import { createBrowserVaultSession } from "../../src/PocketVault.BrowserCore/src/sessions/browser-vault-session.js";
import { normalizeTerm, rank } from "../../src/PocketVault.Web/Client/ui/search.js";
import { identifierToGuid } from "../../src/PocketVault.Web/Client/security/vault-records-transport.js";

const requireWeb = createRequire(new URL("../../src/PocketVault.Web/package.json", import.meta.url));
const { indexedDB } = requireWeb("fake-indexeddb");
const newName = () => `PocketVault.Test.${crypto.randomUUID()}`;
const derive = async (password, salt) => new Uint8Array(await crypto.subtle.digest("SHA-256", new Uint8Array([...password, ...salt])));
async function makeHeader(vaultId = new Uint8Array(16).fill(3)) {
    return createInitialVaultHeader("synthetic-master-password", vaultId, derive);
}
async function captured(task) { return task.catch(error => error); }

test("creates v1 schema; empty snapshot is typed; header initializes once and reopens byte-identically", async () => {
    const databaseName = newName();
    const store = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    assert.ok(await captured(store.fetchSnapshot()) instanceof VaultSnapshotMissingError);
    const header = await makeHeader();
    await store.account.initializeVaultHeader(header);
    await assert.rejects(store.account.initializeVaultHeader(header), VaultLocalPersistenceCorruptError);
    const before = await store.fetchSnapshot();
    await store.close();
    const reopened = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    const after = await reopened.fetchSnapshot();
    assert.deepEqual(after.header, before.header);
    assert.equal(after.version, 2);
    await reopened.close();
});

test("entry and note operations persist ciphertext, clone bytes, use random revisions and enforce atomic CAS", async () => {
    const databaseName = newName();
    const store = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    const header = await makeHeader();
    await store.account.initializeVaultHeader(header);
    const id = crypto.getRandomValues(new Uint8Array(16));
    const payload = new Uint8Array([9, 8, 7]);
    const first = await store.entriesClient.create(header.vaultId, id, payload);
    payload.fill(0);
    const listed = await store.entriesClient.list(header.vaultId);
    assert.deepEqual([...listed[0].envelope], [9, 8, 7]);
    assert.equal(typeof listed[0].revision, "bigint");
    const beforeSignOut = await store.fetchSnapshot();
    await store.account.signOut();
    assert.deepEqual(await store.fetchSnapshot(), beforeSignOut);
    const other = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    const concurrent = await Promise.allSettled([
        store.entriesClient.update(header.vaultId, id, first.revision, new Uint8Array([6, 5])),
        other.entriesClient.update(header.vaultId, id, first.revision, new Uint8Array([4, 3]))
    ]);
    assert.equal(concurrent.filter(result => result.status === "fulfilled").length, 1);
    assert.equal(concurrent.filter(result => result.status === "rejected" && result.reason instanceof VaultLocalPersistenceConflictError).length, 1);
    const second = (await store.entriesClient.list(header.vaultId))[0];
    assert.notEqual(second.revision, first.revision);
    await assert.rejects(store.entriesClient.update(header.vaultId, id, first.revision, new Uint8Array([1])), VaultLocalPersistenceConflictError);
    await assert.rejects(store.entriesClient.create(header.vaultId, id, new Uint8Array([1])), VaultLocalPersistenceConflictError);
    await assert.rejects(store.entriesClient.list(new Uint8Array(16).fill(4)), VaultLocalPersistenceCorruptError);
    const noteId = crypto.getRandomValues(new Uint8Array(16));
    const note = await store.notesClient.create(header.vaultId, noteId, new Uint8Array([4]));
    await store.notesClient.remove(header.vaultId, noteId, note.revision);
    await store.entriesClient.remove(header.vaultId, id, second.revision);
    assert.deepEqual(await store.entriesClient.list(header.vaultId), []);
    await other.close();
    await store.close();
});

test("wrong-password unwrap after reopening fails and leaves persisted ciphertext unchanged", async () => {
    const databaseName = newName();
    const store = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    const header = await makeHeader();
    await store.account.initializeVaultHeader(header);
    const before = await store.fetchSnapshot();
    const prepared = prepareVaultHeaderForUnlock(before.header);
    const wrongKey = await derive(new TextEncoder().encode("wrong synthetic password"), before.header.salt);
    await assert.rejects(unwrapVaultKey(wrongKey, prepared.additionalAuthenticatedData, prepared.wrappedVaultKeyEnvelope));
    wrongKey.fill(0);
    assert.deepEqual(await store.fetchSnapshot(), before);
    await store.close();
});

test("corrupted records, orphan rows, unsupported versions and unavailable IDB fail closed", async () => {
    const badVersionName = newName();
    const version2 = indexedDB.open(badVersionName, 2);
    await new Promise((resolve, reject) => { version2.onsuccess = resolve; version2.onerror = () => reject(version2.error); });
    version2.result.close();
    const unsupported = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName: badVersionName });
    await assert.rejects(unsupported.fetchSnapshot(), VaultLocalPersistenceCorruptError);

    await assert.rejects(createLocalVaultPersistence({ indexedDBFactory: null }).fetchSnapshot(), error => error.name === "VaultLocalPersistenceUnavailableError");

    const orphanName = newName();
    const raw = indexedDB.open(orphanName, 1);
    raw.onupgradeneeded = () => {
        raw.result.createObjectStore("vault", { keyPath: "key" });
        raw.result.createObjectStore("records", { keyPath: ["type", "id"] });
    };
    const rawDb = await new Promise((resolve, reject) => { raw.onsuccess = () => resolve(raw.result); raw.onerror = () => reject(raw.error); });
    const tx = rawDb.transaction("records", "readwrite");
    tx.objectStore("records").put({ type: "entries", id: "00000001-0001-0001-0001-000000000001", revision: 1n, envelope: new Uint8Array([1]) });
    await new Promise((resolve, reject) => { tx.oncomplete = resolve; tx.onerror = () => reject(tx.error); });
    rawDb.close();
    const orphan = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName: orphanName });
    await assert.rejects(orphan.fetchSnapshot(), VaultLocalPersistenceCorruptError);
});

test("malformed header and record fail as corruption without treating storage as empty", async () => {
    for (const kind of ["header", "record"]) {
        const databaseName = newName();
        const raw = indexedDB.open(databaseName, 1);
        raw.onupgradeneeded = () => {
            raw.result.createObjectStore("vault", { keyPath: "key" });
            raw.result.createObjectStore("records", { keyPath: ["type", "id"] });
        };
        const db = await new Promise((resolve, reject) => { raw.onsuccess = () => resolve(raw.result); raw.onerror = () => reject(raw.error); });
        const tx = db.transaction(["vault", "records"], "readwrite");
        if (kind === "header") tx.objectStore("vault").put({ key: "header", header: { broken: true } });
        else tx.objectStore("records").put({ type: "entries", id: "00000001-0001-0001-0001-000000000001", revision: "1", envelope: "plaintext" });
        await new Promise((resolve, reject) => { tx.oncomplete = resolve; tx.onerror = () => reject(tx.error); });
        db.close();
        const store = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
        await assert.rejects(store.fetchSnapshot(), VaultLocalPersistenceCorruptError);
    }
});

test("quota and aborted writes return sanitized errors and preserve the previous record", async () => {
    let quota = false, abortWrite = false;
    const factory = {
        open(...args) {
            const request = indexedDB.open(...args);
            request.addEventListener("success", () => {
                const db = request.result;
                const original = db.transaction.bind(db);
                db.transaction = (stores, mode, ...rest) => {
                    if (mode === "readwrite" && quota) throw new DOMException("synthetic sensitive detail", "QuotaExceededError");
                    const tx = original(stores, mode, ...rest);
                    if (mode === "readwrite" && abortWrite) queueMicrotask(() => { try { tx.abort(); } catch { /* already settled */ } });
                    return tx;
                };
            });
            return request;
        }
    };
    const store = createLocalVaultPersistence({ indexedDBFactory: factory, databaseName: newName() });
    const header = await makeHeader();
    await store.account.initializeVaultHeader(header);
    const id = crypto.getRandomValues(new Uint8Array(16));
    const created = await store.entriesClient.create(header.vaultId, id, new Uint8Array([4, 5]));
    quota = true;
    await assert.rejects(store.notesClient.create(header.vaultId, crypto.getRandomValues(new Uint8Array(16)), new Uint8Array([1])), error => error.name === "VaultLocalPersistenceQuotaError");
    await assert.rejects(store.entriesClient.update(header.vaultId, id, created.revision, new Uint8Array([8])), error => {
        assert.equal(error.name, "VaultLocalPersistenceQuotaError");
        assert.equal(error.message.includes("sensitive detail"), false);
        return true;
    });
    quota = false;
    abortWrite = true;
    await assert.rejects(store.entriesClient.update(header.vaultId, id, created.revision, new Uint8Array([9])));
    abortWrite = false;
    const rows = await store.entriesClient.list(header.vaultId);
    assert.deepEqual([...rows[0].envelope], [4, 5]);
    assert.equal(rows[0].revision, created.revision);
});

test("database contains only encrypted fields and exposes no plaintext-shaped properties", async () => {
    const databaseName = newName();
    const store = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    const header = await makeHeader();
    await store.account.initializeVaultHeader(header);
    const id = crypto.getRandomValues(new Uint8Array(16));
    await store.notesClient.create(header.vaultId, id, new Uint8Array([1, 2, 3]));
    const db = await new Promise((resolve, reject) => { const request = indexedDB.open(databaseName, 1); request.onsuccess = () => resolve(request.result); request.onerror = () => reject(request.error); });
    const tx = db.transaction(["vault", "records"], "readonly");
    const headerRow = await new Promise(resolve => { const request = tx.objectStore("vault").get("header"); request.onsuccess = () => resolve(request.result); });
    const rows = await new Promise(resolve => { const request = tx.objectStore("records").getAll(); request.onsuccess = () => resolve(request.result); });
    assert.deepEqual(Object.keys(headerRow), ["key", "header"]);
    assert.deepEqual(Object.keys(rows[0]).sort(), ["envelope", "id", "revision", "type"]);
    db.close();
    await store.close();
});

test("real BrowserCore envelopes round-trip through local IDB across CRUD, search, lock, wrong password and adapter reopen", async () => {
    const databaseName = newName();
    const store = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    const header = await makeHeader();
    await store.account.initializeVaultHeader(header);
    const session = createBrowserVaultSession({
        unlock: async (password, vaultHeader) => {
            const prepared = prepareVaultHeaderForUnlock(vaultHeader);
            const masterKey = await derive(new TextEncoder().encode(password), vaultHeader.salt);
            try { return await unwrapVaultKey(masterKey, prepared.additionalAuthenticatedData, prepared.wrappedVaultKeyEnvelope); }
            finally { masterKey.fill(0); }
        }
    });
    await session.unlock("synthetic-master-password", header);

    const entryId = crypto.getRandomValues(new Uint8Array(16));
    const entry = {
        id: identifierToGuid(entryId), name: "Synthetic QA login", username: "qa@example.invalid",
        password: "synthetic-entry-password", url: "https://example.invalid", notes: "synthetic entry note",
        category: "QA", tags: ["local-test"], isFavorite: false
    };
    const originalEnvelope = await session.encryptEntry(entryId, entry);
    const originalCopy = originalEnvelope.slice();
    const createdEntry = await store.entriesClient.create(header.vaultId, entryId, originalEnvelope);
    originalEnvelope.fill(0);
    const firstSnapshot = await store.fetchSnapshot();
    assert.equal(Buffer.compare(Buffer.from(firstSnapshot.entries[0].envelope), Buffer.from(originalCopy)), 0, "entry ciphertext is preserved byte-for-byte");
    const openedEntry = await session.decryptEntry(firstSnapshot.entries[0].entryId, firstSnapshot.entries[0].envelope);
    assert.equal(openedEntry.password === entry.password, true, "entry decrypts to the synthetic password");
    assert.equal(openedEntry.isFavorite, false);

    const editedEntry = { ...openedEntry, name: "Synthetic QA login edited", category: "Finance QA", tags: ["edited"], isFavorite: true };
    const editedEntryEnvelope = await session.encryptEntry(entryId, editedEntry);
    const updatedEntry = await store.entriesClient.update(header.vaultId, entryId, createdEntry.revision, editedEntryEnvelope);
    const persistedEntry = (await store.entriesClient.list(header.vaultId))[0];
    const decodedEntry = await session.decryptEntry(entryId, persistedEntry.envelope);
    assert.equal(decodedEntry.name === editedEntry.name, true, "edited entry name persists");
    assert.equal(decodedEntry.category === editedEntry.category && decodedEntry.isFavorite, true, "category and favorite persist encrypted");
    const searchResult = rank([decodedEntry], normalizeTerm("finance qa"), {
        primary: item => item.name,
        secondary: item => [item.username, item.url, item.category, ...item.tags]
    });
    assert.equal(searchResult.length, 1, "search matches the decrypted category");

    const noteId = crypto.getRandomValues(new Uint8Array(16));
    const note = {
        id: identifierToGuid(noteId), title: "Synthetic QA note", content: "synthetic note content",
        category: "QA", createdUtc: 1_700_000_000_000, updatedUtc: 1_700_000_000_000
    };
    const noteEnvelope = await session.encryptNote(noteId, note);
    const createdNote = await store.notesClient.create(header.vaultId, noteId, noteEnvelope);
    const noteSnapshot = await store.fetchSnapshot();
    const openedNote = await session.decryptNote(noteSnapshot.notes[0].noteId, noteSnapshot.notes[0].envelope);
    assert.equal(openedNote.content === note.content, true, "note decrypts after storage");
    const editedNote = { ...openedNote, title: "Synthetic QA note edited", content: "edited synthetic note", updatedUtc: 1_700_000_000_001 };
    const editedNoteEnvelope = await session.encryptNote(noteId, editedNote);
    await store.notesClient.update(header.vaultId, noteId, createdNote.revision, editedNoteEnvelope);
    const persistedNote = (await store.notesClient.list(header.vaultId))[0];
    const decodedNote = await session.decryptNote(noteId, persistedNote.envelope);
    assert.equal(decodedNote.title === editedNote.title && decodedNote.content === editedNote.content, true, "edited note persists encrypted");

    const removedId = crypto.getRandomValues(new Uint8Array(16));
    const removedEntry = { ...entry, id: identifierToGuid(removedId), name: "Synthetic removal test" };
    const removedEnvelope = await session.encryptEntry(removedId, removedEntry);
    const removable = await store.entriesClient.create(header.vaultId, removedId, removedEnvelope);
    await store.entriesClient.remove(header.vaultId, removedId, removable.revision);
    assert.equal((await store.entriesClient.list(header.vaultId)).some(row => row.id === identifierToGuid(removedId)), false, "synthetic entry removal succeeds");

    session.lock();
    await assert.rejects(session.decryptEntry(entryId, persistedEntry.envelope), error => error.name === "BrowserVaultSessionError");
    await store.close();

    const reopened = createLocalVaultPersistence({ indexedDBFactory: indexedDB, databaseName });
    const beforeWrongPassword = await reopened.fetchSnapshot();
    await assert.rejects(session.unlock("wrong synthetic password", beforeWrongPassword.header), error => error.name === "BrowserVaultSessionError");
    assert.deepEqual(await reopened.fetchSnapshot(), beforeWrongPassword, "wrong password does not mutate header or envelopes");
    await session.unlock("synthetic-master-password", beforeWrongPassword.header);
    const afterReopenEntry = (await reopened.entriesClient.list(header.vaultId))[0];
    const afterReopenNote = (await reopened.notesClient.list(header.vaultId))[0];
    assert.equal((await session.decryptEntry(entryId, afterReopenEntry.envelope)).isFavorite, true, "favorite remains after adapter reopen and unlock");
    assert.equal((await session.decryptNote(noteId, afterReopenNote.envelope)).content === editedNote.content, true, "note remains after adapter reopen and unlock");
    session.dispose();
    await reopened.close();
});
