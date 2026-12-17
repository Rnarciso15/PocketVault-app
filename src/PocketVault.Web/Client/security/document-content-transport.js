// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { identifierToGuid } from "./vault-records-transport.js";

// The bytes of a document's content, same-origin only, carrying only sealed blocks
// and identifiers — no decrypted field is in this module's vocabulary, and it never touches the
// "documents" metadata record (vault-records-transport.js, recordType "documents") that names a
// document and points at the content this client fetches and writes.

const ANTIFORGERY_HEADER = "RequestVerificationToken";
const IDEMPOTENCY_HEADER = "Idempotency-Key";
const MAXIMUM_CHUNK_BYTES = (1024 * 1024) + 94;
const MAXIMUM_HEADER_BYTES = 1024;
const MAXIMUM_CHUNKS = 250;
const MAXIMUM_CONTENT_BYTES = 250_000_000;
const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export class DocumentContentTransportError extends Error {
    constructor() {
        super("A document's content is unavailable.");
        this.name = "DocumentContentTransportError";
    }
}

export class DocumentContentSessionError extends Error {
    constructor() {
        super("The web session is not authorized for this vault.");
        this.name = "DocumentContentSessionError";
    }
}

/// A block that already exists with different bytes, an upload begun twice with different totals, a
/// commit that found a gap, or aborting something already committed: the server refused because of
/// what is already there, never because the transport itself failed.
export class DocumentContentConflictError extends Error {
    constructor() {
        super("The document's content changed or does not match what was expected.");
        this.name = "DocumentContentConflictError";
    }
}

function fail() {
    throw new DocumentContentTransportError();
}

function requireIdentifier(value) {
    if (!(value instanceof Uint8Array) || value.length !== 16 || value.every(byte => byte === 0)) {
        fail();
    }
    return value;
}

function toBase64Url(bytes) {
    if (!(bytes instanceof Uint8Array) || bytes.length === 0 || bytes.length > MAXIMUM_HEADER_BYTES) {
        fail();
    }
    let binary = "";
    for (const byte of bytes) { binary += String.fromCharCode(byte); }
    return btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "");
}

function readBase64Url(value) {
    if (typeof value !== "string" || value.length === 0 || value.includes("=") ||
        !/^[A-Za-z0-9_-]+$/.test(value) || value.length % 4 === 1) {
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
    if (bytes.length === 0 || bytes.length > MAXIMUM_HEADER_BYTES) { fail(); }
    return bytes;
}

function classify(status) {
    if (status === 401 || status === 404) { throw new DocumentContentSessionError(); }
    if (status === 409) { throw new DocumentContentConflictError(); }
    if (status === 413) { throw new DocumentContentConflictError(); }
    fail();
}

function parseMetadata(value) {
    if (value === null || typeof value !== "object" || Array.isArray(value)) { fail(); }
    if (value.state !== "uploading" && value.state !== "committed" && value.state !== "aborted") { fail(); }
    if (!Number.isInteger(value.totalChunks) || value.totalChunks < 1 || value.totalChunks > MAXIMUM_CHUNKS) { fail(); }
    if (!Number.isSafeInteger(value.totalContentBytes) || value.totalContentBytes < 1 || value.totalContentBytes > MAXIMUM_CONTENT_BYTES) { fail(); }
    if (value.header !== null && typeof value.header !== "string") { fail(); }
    return Object.freeze({
        state: value.state,
        totalChunks: value.totalChunks,
        totalContentBytes: value.totalContentBytes,
        header: value.header === null ? null : readBase64Url(value.header)
    });
}

export function createDocumentContentClient(dependencies = {}) {
    const fetchImplementation = dependencies.fetch ??
        (typeof fetch === "undefined" ? null : fetch.bind(globalThis));

    async function antiforgery() {
        let response;
        try {
            response = await fetchImplementation("/api/auth/antiforgery", { method: "GET", cache: "no-store", credentials: "same-origin" });
        } catch { fail(); }
        if (!response || !response.ok) { fail(); }
        let token;
        try { token = (await response.json())?.requestToken; } catch { fail(); }
        if (typeof token !== "string" || token.length === 0) { fail(); }
        return token;
    }

    async function sendJson(path, method, body) {
        const headers = { "Accept": "application/json" };
        if (body !== undefined) {
            headers["Content-Type"] = "application/json";
            headers[ANTIFORGERY_HEADER] = await antiforgery();
            headers[IDEMPOTENCY_HEADER] = dependencies.idempotencyKey?.() ?? crypto.randomUUID();
        }
        return await sendRaw(path, method, headers, body === undefined ? undefined : JSON.stringify(body));
    }

    async function sendRaw(path, method, headers, body) {
        let response;
        try {
            response = await fetchImplementation(path, { method, cache: "no-store", credentials: "same-origin", headers, body });
        } catch { fail(); }
        if (!response) { fail(); }
        if (!response.ok) { classify(response.status); }
        return response;
    }

    async function json(response) {
        try { return await response.json(); } catch { fail(); }
    }

    function contentUrl(vaultId, contentId) {
        return `/api/vaults/${identifierToGuid(requireIdentifier(vaultId))}/documents/${identifierToGuid(requireIdentifier(contentId))}`;
    }

    function chunkUrl(vaultId, contentId, index) {
        if (!Number.isInteger(index) || index < 0 || index >= MAXIMUM_CHUNKS) { fail(); }
        return `${contentUrl(vaultId, contentId)}/chunks/${index}`;
    }

    return Object.freeze({
        async begin(vaultId, contentId, totalChunks, totalContentBytes) {
            if (!Number.isInteger(totalChunks) || totalChunks < 1 || totalChunks > MAXIMUM_CHUNKS) { fail(); }
            if (!Number.isSafeInteger(totalContentBytes) || totalContentBytes < 1 || totalContentBytes > MAXIMUM_CONTENT_BYTES) { fail(); }
            await sendJson(contentUrl(vaultId, contentId), "POST", { totalChunks, totalContentBytes });
        },
        async putChunk(vaultId, contentId, index, envelope) {
            if (!(envelope instanceof Uint8Array) || envelope.length === 0 || envelope.length > MAXIMUM_CHUNK_BYTES) { fail(); }
            const csrf = await antiforgery();
            await sendRaw(chunkUrl(vaultId, contentId, index), "PUT",
                { "Content-Type": "application/octet-stream", [ANTIFORGERY_HEADER]: csrf }, envelope);
        },
        async commit(vaultId, contentId, header) {
            await sendJson(`${contentUrl(vaultId, contentId)}/commit`, "POST", { header: toBase64Url(header) });
        },
        async getMetadata(vaultId, contentId) {
            return parseMetadata(await json(await sendRaw(contentUrl(vaultId, contentId), "GET", { "Accept": "application/json" })));
        },
        async getChunk(vaultId, contentId, index) {
            const response = await sendRaw(chunkUrl(vaultId, contentId, index), "GET", {}, undefined);
            const bytes = new Uint8Array(await response.arrayBuffer());
            if (bytes.length === 0 || bytes.length > MAXIMUM_CHUNK_BYTES) { fail(); }
            return bytes;
        },
        async abort(vaultId, contentId) {
            await sendJson(contentUrl(vaultId, contentId), "DELETE", {});
        }
    });
}
