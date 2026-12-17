// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import {
    BrowserVaultSessionError,
    createBrowserVaultSession
} from "../../src/PocketVault.Web/Client/security/browser-vault-session.js";

class FakeEventTarget {
    constructor() {
        this.handlers = new Map();
        this.visibilityState = "visible";
    }

    addEventListener(type, handler) {
        this.handlers.set(type, handler);
    }

    removeEventListener(type) {
        this.handlers.delete(type);
    }

    emit(type) {
        this.handlers.get(type)?.();
    }
}

function deferred() {
    let resolve;
    let reject;
    const promise = new Promise((promiseResolve, promiseReject) => {
        resolve = promiseResolve;
        reject = promiseReject;
    });

    return { promise, resolve, reject };
}

function createHarness(overrides = {}) {
    let clock = 0;
    const timers = new Map();
    let nextTimer = 1;
    const document = new FakeEventTarget();
    const window = new FakeEventTarget();
    const imported = [];
    const key = Object.freeze({ kind: "synthetic-non-extractable-key" });
    const derivationKey = Object.freeze({ kind: "synthetic-hkdf-key" });
    const contentKeyCalls = [];
    const rawVaultKey = overrides.rawVaultKey ?? Uint8Array.from({ length: 32 }, () => 23);
    const session = createBrowserVaultSession({
        now: () => clock,
        setTimeout: (callback, delay) => {
            const handle = nextTimer++;
            timers.set(handle, { callback, delay });
            return handle;
        },
        clearTimeout: handle => timers.delete(handle),
        document,
        window,
        unlock: overrides.unlock ?? (async () => rawVaultKey),
        importVaultKey: overrides.importVaultKey ?? (async bytes => {
            imported.push(bytes);
            return { cryptoKey: key, derivationKey };
        }),
        prepareEntry: overrides.prepareEntry ?? (() => ({ envelope: Object.freeze({}) })),
        decryptEntry: overrides.decryptEntry ?? (async () => Uint8Array.of(1, 2, 3)),
        decodeEntry: overrides.decodeEntry ?? (() => Object.freeze({ name: "synthetic entry" })),
        prepareNote: overrides.prepareNote ?? (() => ({ envelope: Object.freeze({}) })),
        decryptNote: overrides.decryptNote ?? (async () => Uint8Array.of(4, 5, 6)),
        decodeNote: overrides.decodeNote ?? (() => Object.freeze({ title: "synthetic note" })),
        encryptNote: overrides.encryptNote ?? (async () => Uint8Array.of(9, 8, 7)),
        encryptEntry: overrides.encryptEntry ?? (async () => Uint8Array.of(6, 5, 4)),
        prepareDocumentMetadata: overrides.prepareDocumentMetadata ?? (() => ({ envelope: Object.freeze({}) })),
        decryptDocumentMetadata: overrides.decryptDocumentMetadata ?? (async () => Uint8Array.of(19, 20, 21)),
        decodeDocumentMetadata: overrides.decodeDocumentMetadata ?? (() => Object.freeze({ fileName: "synthetic document" })),
        encryptDocumentMetadata: overrides.encryptDocumentMetadata ?? (async () => Uint8Array.of(22, 23, 24)),
        deriveDocumentContentKey: overrides.deriveDocumentContentKey ?? (async (...args) => {
            contentKeyCalls.push(args);
            return Object.freeze({ kind: "synthetic-content-key", forContentId: args[3] });
        }),
        encryptDocumentHeader: overrides.encryptDocumentHeader ?? (async () => Uint8Array.of(10, 11, 12)),
        decryptDocumentHeader: overrides.decryptDocumentHeader ?? (async () => Object.freeze({ contentKeySalt: Uint8Array.of(1) })),
        encryptDocumentChunk: overrides.encryptDocumentChunk ?? (async () => Uint8Array.of(13, 14, 15)),
        decryptDocumentChunk: overrides.decryptDocumentChunk ?? (async () => Uint8Array.of(16, 17, 18)),
        timeoutMinutes: overrides.timeoutMinutes ?? 5
    });

    return {
        session,
        document,
        window,
        imported,
        rawVaultKey,
        setClock(value) { clock = value; },
        timers,
        key,
        derivationKey,
        contentKeyCalls
    };
}

async function assertSessionFailure(action) {
    await assert.rejects(action, error => {
        assert.equal(error instanceof BrowserVaultSessionError, true);
        assert.equal(error.message, "Vault session is unavailable.");
        assert.equal("cause" in error, false);
        return true;
    });
}

{
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));

    assert.equal(harness.session.isUnlocked, true);
    assert.deepEqual([...harness.rawVaultKey], Array(32).fill(0));
    assert.equal(harness.imported[0], harness.rawVaultKey);
    assert.equal("vaultKey" in harness.session, false);
    assert.equal("cryptoKey" in harness.session, false);
    assert.equal("withVaultKey" in harness.session, false);
    assert.deepEqual(Object.keys(harness.session), [
        "isUnlocked", "unlock", "decryptEntry", "decryptNote", "encryptNote", "encryptEntry",
        "decryptDocumentMetadata", "encryptDocumentMetadata",
        "encryptDocumentHeader", "decryptDocumentHeader", "encryptDocumentChunk", "decryptDocumentChunk",
        "lock", "recordActivity", "dispose"
    ]);

    assert.equal(harness.session.lock(), true);
    assert.equal(harness.session.isUnlocked, false);
    assert.equal(harness.session.lock(), false);
    await assertSessionFailure(() => harness.session.decryptEntry({}, new Uint8Array()));
}

{
    const produced = Uint8Array.of(7, 8, 9);
    const harness = createHarness({ encryptNote: async () => produced });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const envelope = await harness.session.encryptNote(new Uint8Array(16).fill(1), Object.freeze({}));
    assert.equal(envelope, produced);
    assert.deepEqual([...produced], [7, 8, 9]);
}

{
    const pendingEncrypt = deferred();
    const produced = Uint8Array.of(7, 8, 9);
    const harness = createHarness({ encryptNote: () => pendingEncrypt.promise });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const operation = harness.session.encryptNote(new Uint8Array(16).fill(1), Object.freeze({}));
    harness.session.lock();
    pendingEncrypt.resolve(produced);
    await assertSessionFailure(() => operation);
    assert.deepEqual([...produced], [0, 0, 0]);
}

{
    const produced = Uint8Array.of(4, 3, 2);
    const harness = createHarness({ encryptEntry: async () => produced });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const envelope = await harness.session.encryptEntry(new Uint8Array(16).fill(1), Object.freeze({}));
    assert.equal(envelope, produced);
    assert.deepEqual([...produced], [4, 3, 2]);
    harness.session.lock();
    await assertSessionFailure(() => harness.session.encryptEntry(new Uint8Array(16).fill(1), Object.freeze({})));
}

{
    const pendingEncrypt = deferred();
    const produced = Uint8Array.of(4, 3, 2);
    const harness = createHarness({ encryptEntry: () => pendingEncrypt.promise });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const operation = harness.session.encryptEntry(new Uint8Array(16).fill(1), Object.freeze({}));
    harness.session.lock();
    pendingEncrypt.resolve(produced);
    await assertSessionFailure(() => operation);
    assert.deepEqual([...produced], [0, 0, 0], "an envelope produced after lock never escapes the session");
}

{
    const harness = createHarness({ encryptEntry: async () => { throw new Error("synthetic encrypt failure"); } });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    await assertSessionFailure(() => harness.session.encryptEntry(new Uint8Array(16).fill(1), Object.freeze({})));
    assert.equal(harness.session.isUnlocked, false, "an invalid entry fails the session closed");
}

{
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const note = await harness.session.decryptNote(new Uint8Array(16).fill(1), new Uint8Array());
    assert.equal(note.title, "synthetic note");
    harness.session.lock();
    await assertSessionFailure(() => harness.session.decryptNote(new Uint8Array(16).fill(1), new Uint8Array()));
}

{
    const plaintext = Uint8Array.of(7, 8, 9);
    const pendingDecrypt = deferred();
    const harness = createHarness({ decryptNote: () => pendingDecrypt.promise });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const operation = harness.session.decryptNote(new Uint8Array(16).fill(1), new Uint8Array());
    harness.session.lock();
    pendingDecrypt.resolve(plaintext);
    await assertSessionFailure(() => operation);
    assert.deepEqual([...plaintext], [0, 0, 0]);
}

{
    const plaintext = Uint8Array.of(9, 8, 7);
    const pendingDecrypt = deferred();
    const harness = createHarness({ decryptEntry: () => pendingDecrypt.promise });
    await harness.session.unlock("synthetic-password", Object.freeze({}));

    const operation = harness.session.decryptEntry({}, new Uint8Array());
    assert.equal(harness.session.lock(), true);
    pendingDecrypt.resolve(plaintext);

    await assertSessionFailure(() => operation);
    assert.deepEqual([...plaintext], [0, 0, 0]);
}

{
    const pendingUnlock = deferred();
    const rawVaultKey = Uint8Array.from({ length: 32 }, () => 41);
    const harness = createHarness({ unlock: () => pendingUnlock.promise, rawVaultKey });
    const operation = harness.session.unlock("synthetic-password", Object.freeze({}));

    assert.equal(harness.session.lock(), true);
    pendingUnlock.resolve(rawVaultKey);

    await assertSessionFailure(() => operation);
    assert.equal(harness.session.isUnlocked, false);
    assert.deepEqual([...rawVaultKey], Array(32).fill(0));
}

{
    const harness = createHarness({ unlock: async () => { throw new Error("synthetic failure"); } });
    await assertSessionFailure(() => harness.session.unlock("synthetic-password", Object.freeze({})));
    assert.equal(harness.session.isUnlocked, false);
}

{
    const plaintext = Uint8Array.of(4, 5, 6);
    const harness = createHarness({
        decryptEntry: async () => plaintext,
        decodeEntry: () => { throw new Error("synthetic decrypt failure"); }
    });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    await assertSessionFailure(() => harness.session.decryptEntry({}, new Uint8Array()));
    assert.equal(harness.session.isUnlocked, false);
    assert.deepEqual([...plaintext], [0, 0, 0]);
}

{
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    harness.setClock((5 * 60 * 1000) - 1);
    assert.equal(harness.session.recordActivity(), true);
    harness.setClock((10 * 60 * 1000) - 2);
    assert.equal(harness.session.isUnlocked, true);
    harness.setClock((10 * 60 * 1000) - 1);
    assert.equal(harness.session.isUnlocked, false);
}

{
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    harness.setClock(5 * 60 * 1000);
    await assertSessionFailure(() => harness.session.decryptEntry({}, new Uint8Array()));
    assert.equal(harness.session.isUnlocked, false);
}

{
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    harness.document.visibilityState = "hidden";
    harness.document.emit("visibilitychange");
    assert.equal(harness.session.isUnlocked, false);

    await harness.session.unlock("synthetic-password", Object.freeze({}));
    harness.window.emit("pagehide");
    assert.equal(harness.session.isUnlocked, false);
}

{
    const first = createHarness();
    const second = createHarness();
    await first.session.unlock("synthetic-password", Object.freeze({}));
    await second.session.unlock("synthetic-password", Object.freeze({}));
    first.session.lock();
    assert.equal(first.session.isUnlocked, false);
    assert.equal(second.session.isUnlocked, true);
}

// Document metadata: the "documents" record itself — name, description, media type,
// hashes and linked entry ids — encrypted with the vault key exactly like an entry or a note, and
// gated by the same lock/generation discipline.

{
    const produced = Uint8Array.of(22, 23, 24);
    const harness = createHarness({ encryptDocumentMetadata: async () => produced });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const envelope = await harness.session.encryptDocumentMetadata(new Uint8Array(16).fill(1), Object.freeze({}));
    assert.equal(envelope, produced);
    assert.deepEqual([...produced], [22, 23, 24]);
    harness.session.lock();
    await assertSessionFailure(() => harness.session.encryptDocumentMetadata(new Uint8Array(16).fill(1), Object.freeze({})));
}

{
    const pendingEncrypt = deferred();
    const produced = Uint8Array.of(22, 23, 24);
    const harness = createHarness({ encryptDocumentMetadata: () => pendingEncrypt.promise });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const operation = harness.session.encryptDocumentMetadata(new Uint8Array(16).fill(1), Object.freeze({}));
    harness.session.lock();
    pendingEncrypt.resolve(produced);
    await assertSessionFailure(() => operation);
    assert.deepEqual([...produced], [0, 0, 0], "an envelope produced after lock never escapes the session");
}

{
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const document = await harness.session.decryptDocumentMetadata(new Uint8Array(16).fill(1), new Uint8Array());
    assert.equal(document.fileName, "synthetic document");
    harness.session.lock();
    await assertSessionFailure(() => harness.session.decryptDocumentMetadata(new Uint8Array(16).fill(1), new Uint8Array()));
}

{
    const plaintext = Uint8Array.of(19, 20, 21);
    const pendingDecrypt = deferred();
    const harness = createHarness({ decryptDocumentMetadata: () => pendingDecrypt.promise });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const operation = harness.session.decryptDocumentMetadata(new Uint8Array(16).fill(1), new Uint8Array());
    harness.session.lock();
    pendingDecrypt.resolve(plaintext);
    await assertSessionFailure(() => operation);
    assert.deepEqual([...plaintext], [0, 0, 0]);
}

{
    const harness = createHarness({
        decryptDocumentMetadata: async () => Uint8Array.of(1, 2, 3),
        decodeDocumentMetadata: () => { throw new Error("synthetic decode failure"); }
    });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    await assertSessionFailure(() => harness.session.decryptDocumentMetadata(new Uint8Array(16).fill(1), new Uint8Array()));
    assert.equal(harness.session.isUnlocked, false);
}

// Documents: encrypting and decrypting a header or a block only ever goes through the session,
// gated by the same lock/generation discipline as an entry or a note.

{
    const vaultHeader = Object.freeze({ vaultId: new Uint8Array(16).fill(9) });
    const produced = Uint8Array.of(10, 11, 12);
    const calls = [];
    const harness = createHarness({
        encryptDocumentHeader: async (...args) => { calls.push(args); return produced; }
    });
    await harness.session.unlock("synthetic-password", vaultHeader);
    const documentId = new Uint8Array(16).fill(2);
    const contentId = new Uint8Array(16).fill(3);
    const envelope = await harness.session.encryptDocumentHeader(documentId, contentId, { totalChunks: 1 });
    assert.equal(envelope, produced);
    assert.equal(calls[0][1], vaultHeader.vaultId, "the vault's own identity comes from the session, never a caller-supplied one");
    assert.equal(calls[0][2], documentId);
    assert.equal(calls[0][3], contentId);

    harness.session.lock();
    await assertSessionFailure(() => harness.session.encryptDocumentHeader(documentId, contentId, { totalChunks: 1 }));
}

{
    const decoded = Object.freeze({ contentKeySalt: Uint8Array.of(1, 2) });
    const harness = createHarness({ decryptDocumentHeader: async () => decoded });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const result = await harness.session.decryptDocumentHeader(new Uint8Array(16).fill(1), new Uint8Array(16).fill(2), new Uint8Array());
    assert.equal(result, decoded);
    harness.session.lock();
    await assertSessionFailure(() => harness.session.decryptDocumentHeader(new Uint8Array(16).fill(1), new Uint8Array(16).fill(2), new Uint8Array()));
}

{
    // A content key is derived once per contentId and reused for every chunk of the same content — not
    // re-derived on every call — but a different contentId derives its own.
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const documentId = new Uint8Array(16).fill(2);
    const contentId = new Uint8Array(16).fill(3);
    const salt = new Uint8Array(32).fill(4);
    const plaintext = new TextEncoder().encode("chunk");

    await harness.session.encryptDocumentChunk(documentId, contentId, salt, 0, 2, 100, plaintext);
    await harness.session.encryptDocumentChunk(documentId, contentId, salt, 1, 2, 100, plaintext);
    assert.equal(harness.contentKeyCalls.length, 1, "the second block reuses the key the first one derived");

    const otherContentId = new Uint8Array(16).fill(5);
    await harness.session.encryptDocumentChunk(documentId, otherContentId, salt, 0, 1, 100, plaintext);
    assert.equal(harness.contentKeyCalls.length, 2, "a different content derives its own key");
}

{
    // Locking clears the cache: a key derived before a lock is never reused after unlocking again, even for
    // the exact same contentId.
    const harness = createHarness();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const documentId = new Uint8Array(16).fill(2);
    const contentId = new Uint8Array(16).fill(3);
    const salt = new Uint8Array(32).fill(4);
    const plaintext = new TextEncoder().encode("chunk");

    await harness.session.encryptDocumentChunk(documentId, contentId, salt, 0, 1, 100, plaintext);
    harness.session.lock();
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    await harness.session.encryptDocumentChunk(documentId, contentId, salt, 0, 1, 100, plaintext);
    assert.equal(harness.contentKeyCalls.length, 2);
}

{
    const produced = Uint8Array.of(13, 14, 15);
    const harness = createHarness({ encryptDocumentChunk: async () => produced });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const documentId = new Uint8Array(16).fill(2);
    const contentId = new Uint8Array(16).fill(3);
    const salt = new Uint8Array(32).fill(4);
    const envelope = await harness.session.encryptDocumentChunk(documentId, contentId, salt, 0, 1, 100, new Uint8Array(10));
    assert.equal(envelope, produced);
    harness.session.lock();
    await assertSessionFailure(() => harness.session.encryptDocumentChunk(documentId, contentId, salt, 0, 1, 100, new Uint8Array(10)));
}

{
    const plaintext = Uint8Array.of(16, 17, 18);
    const harness = createHarness({ decryptDocumentChunk: async () => plaintext });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const documentId = new Uint8Array(16).fill(2);
    const contentId = new Uint8Array(16).fill(3);
    const salt = new Uint8Array(32).fill(4);
    const result = await harness.session.decryptDocumentChunk(documentId, contentId, salt, 0, 1, 100, new Uint8Array());
    assert.equal(result, plaintext);
    harness.session.lock();
    await assertSessionFailure(() => harness.session.decryptDocumentChunk(documentId, contentId, salt, 0, 1, 100, new Uint8Array()));
}

{
    // A chunk still encrypting when the session locks must never hand back its envelope, exactly like an
    // entry or a note.
    const pendingEncrypt = deferred();
    const produced = Uint8Array.of(13, 14, 15);
    const harness = createHarness({ encryptDocumentChunk: () => pendingEncrypt.promise });
    await harness.session.unlock("synthetic-password", Object.freeze({}));
    const operation = harness.session.encryptDocumentChunk(
        new Uint8Array(16).fill(2), new Uint8Array(16).fill(3), new Uint8Array(32).fill(4), 0, 1, 100, new Uint8Array(10));
    // Two microtask ticks let the (already-resolved, by default) content-key derivation finish and the
    // pending encrypt actually start, so the lock below lands during the encrypt itself, not before it.
    await Promise.resolve();
    await Promise.resolve();
    harness.session.lock();
    pendingEncrypt.resolve(produced);
    await assertSessionFailure(() => operation);
    assert.deepEqual([...produced], [0, 0, 0], "a block produced after lock never escapes the session");
}

const source = await readFile(
    new URL("../../src/PocketVault.BrowserCore/src/sessions/browser-vault-session.js", import.meta.url),
    "utf8"
) + await readFile(new URL("../../src/PocketVault.Web/Client/security/browser-vault-session.js", import.meta.url), "utf8");

for (const forbidden of [
    "localStorage", "sessionStorage", "indexedDB", "caches.", "fetch(", "console.",
    "BroadcastChannel", "withVaultKey"
]) {
    assert.equal(source.includes(forbidden), false, `Session must not contain ${forbidden}`);
}

assert.equal(source.includes("beforeunload"), false);
console.log("Browser vault session lifecycle tests passed.");
