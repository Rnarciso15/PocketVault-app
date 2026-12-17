// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    prepareVaultEntryForDecrypt
} from "../records/vault-entry-context.js";

import {
    decryptVaultEntryWithCryptoKey
} from "../records/vault-entry.js";

import {
    decodeVaultEntryPayload
} from "../records/vault-entry-payload.js";

import {
    prepareVaultNoteForDecrypt
} from "../records/vault-note-context.js";

import {
    decodeVaultNotePayload
} from "../records/vault-note-payload.js";

import {
    encryptVaultNoteWithCryptoKey
} from "../records/vault-note-encryption.js";

import {
    encryptVaultEntryWithCryptoKey
} from "../records/vault-entry-encryption.js";

import {
    prepareVaultDocumentForDecrypt
} from "../records/vault-document-context.js";

import {
    decodeVaultDocumentPayload
} from "../records/vault-document-payload.js";

import {
    encryptVaultDocumentWithCryptoKey
} from "../records/vault-document-encryption.js";

import {
    deriveDocumentContentKey,
    encryptDocumentHeaderWithCryptoKey,
    decryptDocumentHeaderWithCryptoKey,
    encryptDocumentChunkWithCryptoKey,
    decryptDocumentChunkWithCryptoKey
} from "../records/document-encryption.js";

import { EntryNotPreservableError } from "../records/unknown-members.js";
import { deriveSharingWrapKey, unwrapIdentity, wrapIdentity } from "../sharing/sharing-identity.js";

const VAULT_KEY_SIZE = 32;
const DEFAULT_TIMEOUT_MINUTES = 5;
const ALLOWED_TIMEOUT_MINUTES = Object.freeze([1, 5, 15, 30]);

export class BrowserVaultSessionError extends Error {
    constructor() {
        super("Vault session is unavailable.");
        this.name = "BrowserVaultSessionError";
    }
}

function fail() {
    throw new BrowserVaultSessionError();
}

function requireTimeoutMinutes(value) {
    if (!ALLOWED_TIMEOUT_MINUTES.includes(value)) {
        throw new TypeError("Vault session timeout is invalid.");
    }

    return value;
}

// Two non-extractable keys come out of the same raw bytes, imported before the caller zeroes them:
// one for AES-GCM (entries, notes, a document's own header), one for HKDF (deriving a document's
// per-content key, ADR-0036 F7). WebCrypto never lets one key do both, and there is no operation that
// turns one into the other without the raw bytes passing through JavaScript again — so both are
// imported here, once, while the raw key still exists, exactly as the single AES-GCM import always was.
async function importVaultKey(rawVaultKey) {
    if (!(rawVaultKey instanceof Uint8Array) ||
        rawVaultKey.length !== VAULT_KEY_SIZE) {
        throw new TypeError("Vault key is invalid.");
    }

    const [cryptoKey, derivationKey] = await Promise.all([
        crypto.subtle.importKey("raw", rawVaultKey, { name: "AES-GCM" }, false, ["encrypt", "decrypt"]),
        crypto.subtle.importKey("raw", rawVaultKey, "HKDF", false, ["deriveKey"])
    ]);
    return { cryptoKey, derivationKey };
}

// A session is deliberately created per tab. This module keeps no global session,
// uses no persistent browser storage, and performs no network requests.
export function createBrowserVaultSession(options = {}) {
    const timeoutMinutes = requireTimeoutMinutes(
        options.timeoutMinutes ?? DEFAULT_TIMEOUT_MINUTES
    );
    const now = options.now ?? Date.now;
    const schedule = options.setTimeout ?? setTimeout;
    const cancelSchedule = options.clearTimeout ?? clearTimeout;
    const unlock = options.unlock;
    const onLock = options.onLock;
    const importKey = options.importVaultKey ?? importVaultKey;
    const prepareEntry = options.prepareEntry ?? prepareVaultEntryForDecrypt;
    const decrypt = options.decryptEntry ?? decryptVaultEntryWithCryptoKey;
    const decode = options.decodeEntry ?? decodeVaultEntryPayload;
    const prepareNote = options.prepareNote ?? prepareVaultNoteForDecrypt;
    const decryptNoteEnvelope = options.decryptNote ?? decryptVaultEntryWithCryptoKey;
    const decodeNote = options.decodeNote ?? decodeVaultNotePayload;
    const encryptNoteEnvelope = options.encryptNote ?? encryptVaultNoteWithCryptoKey;
    const encryptEntryEnvelope = options.encryptEntry ?? encryptVaultEntryWithCryptoKey;
    const prepareDocumentMetadata = options.prepareDocumentMetadata ?? prepareVaultDocumentForDecrypt;
    const decryptDocumentMetadataEnvelope = options.decryptDocumentMetadata ?? decryptVaultEntryWithCryptoKey;
    const decodeDocumentMetadata = options.decodeDocumentMetadata ?? decodeVaultDocumentPayload;
    const encryptDocumentMetadataEnvelope = options.encryptDocumentMetadata ?? encryptVaultDocumentWithCryptoKey;
    const deriveContentKey = options.deriveDocumentContentKey ?? deriveDocumentContentKey;
    const encryptDocHeader = options.encryptDocumentHeader ?? encryptDocumentHeaderWithCryptoKey;
    const decryptDocHeader = options.decryptDocumentHeader ?? decryptDocumentHeaderWithCryptoKey;
    const encryptDocChunk = options.encryptDocumentChunk ?? encryptDocumentChunkWithCryptoKey;
    const decryptDocChunk = options.decryptDocumentChunk ?? decryptDocumentChunkWithCryptoKey;

    let state = "locked";
    let generation = 0;
    let vaultCryptoKey = null;
    let vaultDerivationKey = null;
    let pendingRawVaultKey = null;
    let header = null;
    let deadline = null;
    let timeoutHandle = null;
    // A content key is derived once per contentId and reused for every block of the same upload or
    // download; keyed by generation, so a key from before a lock can never be handed out again after it.
    let contentKeys = new Map();
    // ADR-0062 Fase 0: membros desconhecidos de cada entrada lida nesta sessão, por identificador. A página
    // reconstrói a entrada a partir do formulário (sem eles); a sessão devolve-os ao gravar, para que uma
    // edição nunca apague dados de uma versão mais nova. Só em memória e esquecidos ao bloquear.
    let unknownEntryMembers = new Map();

    function isCurrent(expectedGeneration) {
        return state === "unlocked" &&
            generation === expectedGeneration &&
            vaultCryptoKey !== null;
    }

    function cancelTimer() {
        if (timeoutHandle !== null) {
            cancelSchedule(timeoutHandle);
            timeoutHandle = null;
        }
    }

    function scheduleDeadline() {
        cancelTimer();
        if (state !== "unlocked" || deadline === null) {
            return;
        }

        const delay = Math.max(0, deadline - now());
        timeoutHandle = schedule(() => {
            timeoutHandle = null;
            if (deadline !== null && now() >= deadline) {
                lock();
                return;
            }

            scheduleDeadline();
        }, delay);
    }

    function enforceDeadline() {
        if (state === "unlocked" && deadline !== null && now() >= deadline) {
            lock();
        }
    }

    function requireCurrent(expectedGeneration) {
        enforceDeadline();
        if (!isCurrent(expectedGeneration)) {
            fail();
        }
    }

    // The first part of lock is synchronous. A Web Crypto operation already in
    // progress cannot be cancelled or physically erased, but its result is barred
    // from crossing the generation check below.
    function lock() {
        if (state === "locked") {
            return false;
        }

        state = "locked";
        generation += 1;
        vaultCryptoKey = null;
        vaultDerivationKey = null;
        contentKeys = new Map();
        unknownEntryMembers = new Map();
        if (pendingRawVaultKey instanceof Uint8Array) {
            pendingRawVaultKey.fill(0);
        }
        pendingRawVaultKey = null;
        header = null;
        deadline = null;
        cancelTimer();
        onLock?.();
        return true;
    }

    function recordActivity() {
        enforceDeadline();
        if (state !== "unlocked") {
            return false;
        }

        deadline = now() + (timeoutMinutes * 60 * 1000);
        scheduleDeadline();
        return true;
    }

    async function unlockSession(password, vaultHeader) {
        // A new attempt supersedes a pending one. It does not expose partial state.
        if (state === "unlocked") {
            lock();
        }

        state = "unlocking";
        generation += 1;
        const attemptGeneration = generation;
        let rawVaultKey = null;

        try {
            rawVaultKey = await unlock(password, vaultHeader);
            pendingRawVaultKey = rawVaultKey;
            if (generation !== attemptGeneration || state !== "unlocking") {
                fail();
            }
            const imported = await importKey(rawVaultKey);

            if (generation !== attemptGeneration || state !== "unlocking") {
                fail();
            }

            vaultCryptoKey = imported.cryptoKey;
            vaultDerivationKey = imported.derivationKey;
            header = vaultHeader;
            state = "unlocked";
            recordActivity();
        }
        catch {
            if (generation === attemptGeneration && state === "unlocking") {
                state = "locked";
                vaultCryptoKey = null;
                vaultDerivationKey = null;
                header = null;
                deadline = null;
                cancelTimer();
            }
            fail();
        }
        finally {
            if (rawVaultKey instanceof Uint8Array) {
                rawVaultKey.fill(0);
            }
            if (pendingRawVaultKey === rawVaultKey) {
                pendingRawVaultKey = null;
            }
        }
    }

    function entryIdKey(entryId) {
        return Array.from(entryId, byte => byte.toString(16).padStart(2, "0")).join("");
    }

    async function decryptEntry(entryId, serializedEnvelope) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;
        let plaintext = null;

        try {
            const prepared = prepareEntry(header, entryId, serializedEnvelope);
            plaintext = await decrypt(key, prepared.envelope);

            requireCurrent(operationGeneration);
            const entry = decode(plaintext, entryId);
            requireCurrent(operationGeneration);
            const idKey = entryIdKey(entryId);
            if (entry?.unknownMembers) { unknownEntryMembers.set(idKey, entry.unknownMembers); }
            else { unknownEntryMembers.delete(idKey); }
            return entry;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) {
                throw error;
            }

            lock();
            fail();
        }
        finally {
            key = null;
            if (plaintext instanceof Uint8Array) {
                plaintext.fill(0);
            }
        }
    }

    async function decryptNote(noteId, serializedEnvelope) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;
        let plaintext = null;

        try {
            const prepared = prepareNote(header, noteId, serializedEnvelope);
            plaintext = await decryptNoteEnvelope(key, prepared.envelope);
            requireCurrent(operationGeneration);
            const note = decodeNote(plaintext, noteId);
            requireCurrent(operationGeneration);
            return note;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            key = null;
            if (plaintext instanceof Uint8Array) { plaintext.fill(0); }
        }
    }

    async function encryptNote(noteId, note) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;
        let serializedEnvelope = null;

        try {
            serializedEnvelope = await encryptNoteEnvelope(key, header, noteId, note);
            if (!(serializedEnvelope instanceof Uint8Array)) {
                throw new Error("Invalid PocketVault vault note encryption result.");
            }
            requireCurrent(operationGeneration);
            return serializedEnvelope;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            key = null;
            // On a stale operation the generated envelope must not escape the session.
            if (!isCurrent(operationGeneration) && serializedEnvelope instanceof Uint8Array) {
                serializedEnvelope.fill(0);
            }
        }
    }

    async function encryptEntry(entryId, entry) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;
        let serializedEnvelope = null;

        try {
            const unknown = entry?.unknownMembers ?? unknownEntryMembers.get(entryIdKey(entryId)) ?? null;
            serializedEnvelope = await encryptEntryEnvelope(key, header, entryId, entry, unknown);
            if (!(serializedEnvelope instanceof Uint8Array)) {
                throw new Error("Invalid PocketVault vault entry encryption result.");
            }
            requireCurrent(operationGeneration);
            return serializedEnvelope;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            // Recusar uma edição incompatível não é uma falha da sessão: o cofre continua desbloqueado.
            if (error instanceof EntryNotPreservableError) { throw error; }
            lock();
            fail();
        }
        finally {
            key = null;
            // On a stale operation the generated envelope must not escape the session.
            if (!isCurrent(operationGeneration) && serializedEnvelope instanceof Uint8Array) {
                serializedEnvelope.fill(0);
            }
        }
    }

    // The "documents" record itself: name, description, media type, hashes and linked entry ids.
    // Encrypted with the vault key like an entry or note, never the content key — the metadata row
    // has to be readable to know a content even exists.
    async function decryptDocumentMetadata(documentId, serializedEnvelope) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;
        let plaintext = null;

        try {
            const prepared = prepareDocumentMetadata(header, documentId, serializedEnvelope);
            plaintext = await decryptDocumentMetadataEnvelope(key, prepared.envelope);
            requireCurrent(operationGeneration);
            const document = decodeDocumentMetadata(plaintext, documentId);
            requireCurrent(operationGeneration);
            return document;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            key = null;
            if (plaintext instanceof Uint8Array) { plaintext.fill(0); }
        }
    }

    async function encryptDocumentMetadata(documentId, document) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;
        let serializedEnvelope = null;

        try {
            serializedEnvelope = await encryptDocumentMetadataEnvelope(key, header, documentId, document);
            if (!(serializedEnvelope instanceof Uint8Array)) {
                throw new Error("Invalid PocketVault vault document encryption result.");
            }
            requireCurrent(operationGeneration);
            return serializedEnvelope;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            key = null;
            // On a stale operation the generated envelope must not escape the session.
            if (!isCurrent(operationGeneration) && serializedEnvelope instanceof Uint8Array) {
                serializedEnvelope.fill(0);
            }
        }
    }

    // ---- identidade de partilha (ADR-0100) --------------------------------------------------------------
    // A chave de embrulho é derivada por operação, nunca guardada: bloquear a sessão (ou expirar) torna as privadas
    // irrecuperáveis até novo desbloqueio. A sessão só devolve o blob cifrado ou a identidade recuperada, nunca a chave.

    async function protectSharingIdentity(identity) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        try {
            const blob = await wrapIdentity(identity, await deriveSharingWrapKey(vaultDerivationKey, identity.accountId));
            requireCurrent(operationGeneration);
            return blob;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
    }

    async function recoverSharingIdentity(blob, publicIdentity) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let identity = null;
        try {
            identity = await unwrapIdentity(blob, await deriveSharingWrapKey(vaultDerivationKey, publicIdentity.accountId), publicIdentity);
            requireCurrent(operationGeneration);
            const result = identity;
            identity = null;
            return result;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            fail();
        }
        finally {
            // Uma operação obsoleta nunca deixa privadas em claro para trás.
            if (identity) { identity.signing.privateKey.fill(0); identity.encapsulation.privateKey.fill(0); }
        }
    }

    // ---- document content (ADR-0036, F7) -----------------------------------------------------------
    // A content key is derived once per contentId and reused for every block of the same upload or
    // download. lock() replaces contentKeys with a fresh, empty Map, so a key derived before a lock is
    // simply gone afterward — there is nothing here to separately invalidate.

    async function contentKeyFor(documentId, contentId, salt, operationGeneration) {
        const id = Array.from(contentId, byte => byte.toString(16).padStart(2, "0")).join("");
        const cached = contentKeys.get(id);
        if (cached) {
            return cached;
        }
        const key = await deriveContentKey(vaultDerivationKey, header.vaultId, documentId, contentId, salt);
        requireCurrent(operationGeneration);
        contentKeys.set(id, key);
        return key;
    }

    async function encryptDocumentHeader(documentId, contentId, documentHeader) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;
        let serializedEnvelope = null;

        try {
            serializedEnvelope = await encryptDocHeader(key, header.vaultId, documentId, contentId, documentHeader);
            requireCurrent(operationGeneration);
            return serializedEnvelope;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            key = null;
            if (!isCurrent(operationGeneration) && serializedEnvelope instanceof Uint8Array) {
                serializedEnvelope.fill(0);
            }
        }
    }

    async function decryptDocumentHeader(documentId, contentId, serializedEnvelope) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let key = vaultCryptoKey;

        try {
            const documentHeader = await decryptDocHeader(key, header.vaultId, documentId, contentId, serializedEnvelope);
            requireCurrent(operationGeneration);
            return documentHeader;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            key = null;
        }
    }

    async function encryptDocumentChunk(documentId, contentId, salt, chunkIndex, totalChunks, totalPlaintextBytes, plaintext) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let contentKey = null;
        let serializedEnvelope = null;

        try {
            contentKey = await contentKeyFor(documentId, contentId, salt, operationGeneration);
            requireCurrent(operationGeneration);
            serializedEnvelope = await encryptDocChunk(
                contentKey, header.vaultId, documentId, contentId, chunkIndex, totalChunks, totalPlaintextBytes, plaintext);
            requireCurrent(operationGeneration);
            return serializedEnvelope;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            contentKey = null;
            if (!isCurrent(operationGeneration) && serializedEnvelope instanceof Uint8Array) {
                serializedEnvelope.fill(0);
            }
        }
    }

    async function decryptDocumentChunk(documentId, contentId, salt, chunkIndex, totalChunks, totalPlaintextBytes, serializedEnvelope) {
        enforceDeadline();
        const operationGeneration = generation;
        requireCurrent(operationGeneration);
        let contentKey = null;
        let plaintext = null;

        try {
            contentKey = await contentKeyFor(documentId, contentId, salt, operationGeneration);
            requireCurrent(operationGeneration);
            plaintext = await decryptDocChunk(
                contentKey, header.vaultId, documentId, contentId, chunkIndex, totalChunks, totalPlaintextBytes, serializedEnvelope);
            requireCurrent(operationGeneration);
            return plaintext;
        }
        catch (error) {
            if (error instanceof BrowserVaultSessionError) { throw error; }
            lock();
            fail();
        }
        finally {
            contentKey = null;
            if (!isCurrent(operationGeneration) && plaintext instanceof Uint8Array) {
                plaintext.fill(0);
            }
        }
    }

    return Object.freeze({
        get isUnlocked() {
            enforceDeadline();
            return state === "unlocked";
        },
        unlock: unlockSession,
        decryptEntry,
        decryptNote,
        encryptNote,
        encryptEntry,
        decryptDocumentMetadata,
        encryptDocumentMetadata,
        encryptDocumentHeader,
        decryptDocumentHeader,
        encryptDocumentChunk,
        decryptDocumentChunk,
        protectSharingIdentity,
        recoverSharingIdentity,
        lock,
        recordActivity,
        dispose() {
            lock();
        }
    });
}
