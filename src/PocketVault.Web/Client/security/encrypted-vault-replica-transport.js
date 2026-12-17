// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { guidToIdentifier, identifierToGuid } from "./vault-records-transport.js";

const IDENTIFIER_LENGTH = 16;
const SALT_LENGTH = 16;
const MAXIMUM_ENVELOPE_BYTES = (1024 * 1024) + 128;
const MAXIMUM_NOTES = 20_000;
const MAXIMUM_NOTE_ENVELOPE_BYTES = (512 * 1024) + 128;

export class BrowserEncryptedReplicaError extends Error {
    constructor() {
        super("Encrypted vault data is unavailable.");
        this.name = "BrowserEncryptedReplicaError";
    }
}

// A 401 is the account session ending, not the data being unavailable: the page sends the user back
// to the sign-in instead of saying the vault could not be opened. It carries the name the vault
// page already treats as a lost session.
export class EncryptedReplicaSessionError extends Error {
    constructor() {
        super("The account session ended.");
        this.name = "VaultRecordSessionError";
    }
}

// The vault is too large for the single replica response (413 replica-too-large) and the paginated snapshot could not be
// read either. A distinct type so the page can say so clearly, and so it is never taken for a vault that does not exist.
export class EncryptedReplicaFallbackError extends Error {
    constructor() {
        super("The encrypted vault could not be read in pages.");
        this.name = "EncryptedReplicaFallbackError";
    }
}

// The default for the vault page: any failure reading the snapshot means "no vault yet" except the account session ending and
// a failed paginated fallback (the vault exists; it is only too large to read right now).
export function isReplicaSnapshotMissing(error) {
    return error?.name !== "VaultRecordSessionError" && error?.name !== "EncryptedReplicaFallbackError";
}

function fail() {
    throw new BrowserEncryptedReplicaError();
}

function requireExactObject(value, properties) {
    if (value === null || typeof value !== "object" || Array.isArray(value)) {
        fail();
    }

    const names = Object.keys(value);
    if (
        names.length !== properties.length ||
        names.some(name => !properties.includes(name))
    ) {
        fail();
    }
}

function readInteger(value, minimum, maximum) {
    if (!Number.isSafeInteger(value) || value < minimum || value > maximum) {
        fail();
    }

    return value;
}

function readBase64Url(value, minimumLength, maximumLength) {
    if (
        typeof value !== "string" ||
        value.length === 0 ||
        value.includes("=") ||
        !/^[A-Za-z0-9_-]+$/.test(value) ||
        value.length % 4 === 1
    ) {
        fail();
    }

    let binary;

    try {
        const normalized = value.replaceAll("-", "+").replaceAll("_", "/");
        binary = atob(normalized.padEnd(normalized.length + ((4 - normalized.length % 4) % 4), "="));
    } catch {
        fail();
    }

    const bytes = Uint8Array.from(binary, character => character.charCodeAt(0));
    if (
        bytes.length < minimumLength ||
        bytes.length > maximumLength ||
        toBase64Url(bytes) !== value
    ) {
        fail();
    }

    return bytes;
}

function toBase64Url(bytes) {
    let binary = "";
    for (const byte of bytes) {
        binary += String.fromCharCode(byte);
    }

    return btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "");
}

function readIdentifier(value) {
    const identifier = readBase64Url(value, IDENTIFIER_LENGTH, IDENTIFIER_LENGTH);
    if (identifier.every(byte => byte === 0)) {
        fail();
    }

    return identifier;
}

function parseHeader(value) {
    requireExactObject(value, [
        "formatVersion", "schemaVersion", "vaultId", "kdfAlgorithm",
        "kdfMemoryKiB", "kdfIterations", "kdfParallelism", "salt",
        "vaultKeyId", "wrappedVaultKey"
    ]);

    const formatVersion = readInteger(value.formatVersion, 2, 2);
    const schemaVersion = readInteger(value.schemaVersion, 1, 2);
    const kdfAlgorithm = readInteger(value.kdfAlgorithm, 1, 1);
    const memoryKiB = readInteger(value.kdfMemoryKiB, 64 * 1024, 1024 * 1024);
    const iterations = readInteger(value.kdfIterations, 1, 10);
    const parallelism = readInteger(value.kdfParallelism, 1, 16);

    if (memoryKiB < 8 * parallelism) {
        fail();
    }

    return Object.freeze({
        formatVersion,
        schemaVersion,
        vaultId: readIdentifier(value.vaultId),
        kdfAlgorithm,
        kdfParameters: Object.freeze({
            memoryKiB,
            iterations,
            parallelism
        }),
        salt: readBase64Url(value.salt, SALT_LENGTH, SALT_LENGTH),
        vaultKeyId: readIdentifier(value.vaultKeyId),
        wrappedVaultKey: readBase64Url(value.wrappedVaultKey, 1, MAXIMUM_ENVELOPE_BYTES)
    });
}

function parseEntries(value) {
    if (!Array.isArray(value) || value.length > 20_000) {
        fail();
    }

    const identifiers = new Set();
    return Object.freeze(value.map(entry => {
        requireExactObject(entry, ["entryId", "envelope"]);
        const entryId = readIdentifier(entry.entryId);
        const canonicalId = toBase64Url(entryId);
        if (identifiers.has(canonicalId)) {
            fail();
        }

        identifiers.add(canonicalId);
        return Object.freeze({
            entryId,
            envelope: readBase64Url(entry.envelope, 1, MAXIMUM_ENVELOPE_BYTES)
        });
    }));
}

function parseNotes(value) {
    if (!Array.isArray(value) || value.length > MAXIMUM_NOTES) {
        fail();
    }

    const identifiers = new Set();
    return Object.freeze(value.map(note => {
        requireExactObject(note, ["noteId", "envelope"]);
        const noteId = readIdentifier(note.noteId);
        const canonicalId = toBase64Url(noteId);
        if (identifiers.has(canonicalId)) {
            fail();
        }

        identifiers.add(canonicalId);
        return Object.freeze({
            noteId,
            envelope: readBase64Url(
                note.envelope,
                1,
                MAXIMUM_NOTE_ENVELOPE_BYTES
            )
        });
    }));
}

function parseSnapshot(value) {
    if (value === null || typeof value !== "object" || Array.isArray(value)) {
        fail();
    }

    if (value.version === 1) {
        requireExactObject(value, ["version", "header", "entries"]);
        return Object.freeze({
            version: 1,
            header: parseHeader(value.header),
            entries: parseEntries(value.entries),
            notes: Object.freeze([])
        });
    }

    if (value.version === 2) {
        requireExactObject(value, ["version", "header", "entries", "notes"]);
        return Object.freeze({
            version: 2,
            header: parseHeader(value.header),
            entries: parseEntries(value.entries),
            notes: parseNotes(value.notes)
        });
    }

    fail();
}

async function fetchJson(path, fetchImplementation, onResponse = () => {}) {
    let response;
    try {
        response = await fetchImplementation(path, {
            method: "GET",
            cache: "no-store",
            credentials: "same-origin"
        });
    } catch {
        fail();
    }

    if (response?.status === 401) {
        throw new EncryptedReplicaSessionError();
    }

    if (!response || !response.ok) {
        fail();
    }

    onResponse(response);

    try {
        return await response.json();
    } catch {
        fail();
    }
}

export async function fetchEncryptedVaultHeader(fetchImplementation = fetch) {
    return parseHeader(await fetchJson("/api/vault/header", fetchImplementation));
}

export async function fetchEncryptedVaultEntries(fetchImplementation = fetch) {
    return parseEntries(await fetchJson("/api/vault/entries", fetchImplementation));
}

// The /vault flow uses exactly one GET so header, entry and note envelopes are
// from the same encrypted replica generation. Legacy v1 endpoints remain only
// for the passive pre-v2 surface and reject a v2 replica fail-closed.
// When the copy was last written comes from the Last-Modified header, not the body: the body is the
// strictly validated encrypted projection and carries nothing else. null when it is absent or unusable.
function readLastModified(response) {
    const raw = response?.headers?.get?.("Last-Modified");
    const milliseconds = typeof raw === "string" ? Date.parse(raw) : Number.NaN;
    return Number.isFinite(milliseconds) ? milliseconds : null;
}

export async function fetchEncryptedVaultSnapshot(fetchImplementation = fetch, options = {}) {
    const sleep = options.sleep ?? defaultSleep;
    let response;
    for (let attempt = 0; ; attempt += 1) {
        try {
            response = await fetchImplementation("/api/vault/replica", {
                method: "GET",
                cache: "no-store",
                credentials: "same-origin"
            });
        } catch {
            fail();
        }

        // 503 replica-busy: the server is already serving the most replica reads it allows at once (I4). It is transient by
        // design, so wait for Retry-After and ask again a few times before giving up with the usual "unavailable".
        if (response?.status === 503 && attempt < MAXIMUM_BUSY_RETRIES && await isReplicaBusy(response)) {
            await sleep(retryAfterMilliseconds(response));
            continue;
        }

        break;
    }

    if (response?.status === 401) {
        throw new EncryptedReplicaSessionError();
    }

    // 413 replica-too-large: the vault exceeds what one response may carry. Read it page by page instead (I3).
    if (response?.status === 413) {
        return readPagedSnapshot(response, fetchImplementation, options.sleep ?? defaultSleep);
    }

    if (!response || !response.ok) {
        fail();
    }

    let body;
    try {
        body = await response.json();
    } catch {
        fail();
    }

    const snapshot = parseSnapshot(body);
    return Object.freeze({ ...snapshot, updatedUtc: readLastModified(response) });
}

// --- Paginated fallback -------------------------------------------------------------------------------------------
// The same encrypted projection as the single replica, assembled from the sync snapshot (POST creates a stable view, GET pages
// through it). Documents are metadata the replica never carried and are ignored. Anything unexpected is a fallback failure.

const SNAPSHOT_RECORD_TYPES = Object.freeze({ entries: "entries", notes: "notes", documents: "documents" });
const MAXIMUM_SNAPSHOT_PAGE_RECORDS = 100;
const MAXIMUM_SNAPSHOT_PAGES = 5000;
const MAXIMUM_RATE_LIMIT_RETRIES = 8;
const DEFAULT_RETRY_AFTER_SECONDS = 5;
const MAXIMUM_RETRY_AFTER_SECONDS = 30;
const GUID_TEXT = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const MAXIMUM_BUSY_RETRIES = 3;

async function isReplicaBusy(response) {
    try {
        return (await response.json())?.error === "replica-busy";
    } catch {
        return false;
    }
}

function defaultSleep(milliseconds) {
    return new Promise(resolve => setTimeout(resolve, milliseconds));
}

function retryAfterMilliseconds(response) {
    const raw = response?.headers?.get?.("Retry-After");
    const seconds = typeof raw === "string" && /^[0-9]{1,4}$/.test(raw) ? Number(raw) : DEFAULT_RETRY_AFTER_SECONDS;
    return Math.min(Math.max(seconds, 1), MAXIMUM_RETRY_AFTER_SECONDS) * 1000;
}

async function readPagedSnapshot(tooLargeResponse, fetchImplementation, sleep) {
    let problem;
    try {
        problem = await tooLargeResponse.json();
    } catch {
        fail();
    }

    // Only the documented 413 triggers the fallback; any other 413 keeps its previous meaning (unavailable).
    if (problem === null || typeof problem !== "object" || problem.error !== "replica-too-large") {
        fail();
    }

    try {
        return await assemblePagedSnapshot(parseHeader(problem.header), fetchImplementation, sleep);
    } catch (error) {
        if (error instanceof EncryptedReplicaSessionError) {
            throw error;
        }

        throw new EncryptedReplicaFallbackError();
    }
}

async function send(path, init, fetchImplementation, sleep) {
    for (let attempt = 0; attempt <= MAXIMUM_RATE_LIMIT_RETRIES; attempt += 1) {
        let response;
        try {
            response = await fetchImplementation(path, init);
        } catch {
            fail();
        }

        if (response?.status === 401) {
            throw new EncryptedReplicaSessionError();
        }

        if (response?.status === 429 && attempt < MAXIMUM_RATE_LIMIT_RETRIES) {
            await sleep(retryAfterMilliseconds(response));
            continue;
        }

        if (!response || !response.ok) {
            fail();
        }

        return response;
    }

    fail();
}

async function sendJson(path, init, fetchImplementation, sleep) {
    const response = await send(path, init, fetchImplementation, sleep);
    try {
        return await response.json();
    } catch {
        fail();
    }
}

async function assemblePagedSnapshot(header, fetchImplementation, sleep) {
    const vault = identifierToGuid(header.vaultId);
    const base = { cache: "no-store", credentials: "same-origin" };
    const token = (await sendJson("/api/auth/antiforgery", { method: "GET", ...base }, fetchImplementation, sleep))?.requestToken;
    if (typeof token !== "string" || token.length === 0) {
        fail();
    }

    const created = await sendJson(`/api/vaults/${vault}/sync-snapshots`,
        { method: "POST", ...base, headers: { RequestVerificationToken: token } }, fetchImplementation, sleep);
    if (created === null || typeof created !== "object" || typeof created.snapshotId !== "string" ||
        !GUID_TEXT.test(created.snapshotId) || typeof created.storeVersion !== "string") {
        fail();
    }

    const entries = [];
    const notes = [];
    const seen = new Set();
    let offset = 0;
    for (let pageNumber = 0; pageNumber < MAXIMUM_SNAPSHOT_PAGES; pageNumber += 1) {
        const page = await sendJson(`/api/vaults/${vault}/sync-snapshots/${created.snapshotId}?offset=${offset}`,
            { method: "GET", ...base }, fetchImplementation, sleep);
        requireExactObject(page, ["storeVersion", "snapshotId", "records", "hasMore"]);
        if (page.snapshotId !== created.snapshotId || page.storeVersion !== created.storeVersion ||
            typeof page.hasMore !== "boolean" || !Array.isArray(page.records) ||
            page.records.length > MAXIMUM_SNAPSHOT_PAGE_RECORDS || (page.hasMore && page.records.length === 0)) {
            fail();
        }

        for (const item of page.records) {
            requireExactObject(item, ["recordType", "recordId", "revision", "envelope"]);
            if (typeof item.recordType !== "string" || !Object.hasOwn(SNAPSHOT_RECORD_TYPES, item.recordType) ||
                typeof item.revision !== "string" || !/^[1-9][0-9]{0,18}$/.test(item.revision) ||
                typeof item.recordId !== "string") {
                fail();
            }

            const identifier = guidToIdentifier(item.recordId);
            const key = `${item.recordType}:${item.recordId}`;
            if (seen.has(key)) {
                fail();
            }

            seen.add(key);
            if (item.recordType === "entries") {
                entries.push(Object.freeze({ entryId: identifier, envelope: readBase64Url(item.envelope, 1, MAXIMUM_ENVELOPE_BYTES) }));
            } else if (item.recordType === "notes") {
                notes.push(Object.freeze({ noteId: identifier, envelope: readBase64Url(item.envelope, 1, MAXIMUM_NOTE_ENVELOPE_BYTES) }));
            } else {
                readBase64Url(item.envelope, 1, MAXIMUM_ENVELOPE_BYTES);
            }

            if (entries.length > 20_000 || notes.length > MAXIMUM_NOTES) {
                fail();
            }
        }

        offset += page.records.length;
        if (!page.hasMore) {
            // The snapshot carries no per-record timestamp: the "copy age" is unknown here (same as an absent Last-Modified).
            return Object.freeze({
                version: 2,
                header,
                entries: Object.freeze(entries),
                notes: Object.freeze(notes),
                updatedUtc: null
            });
        }
    }

    fail();
}
