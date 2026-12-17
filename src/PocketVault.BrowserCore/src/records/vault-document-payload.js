// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const IDENTIFIER_SIZE = 16;
const MAXIMUM_FILE_NAME_LENGTH = 260;
const MAXIMUM_DESCRIPTION_LENGTH = 4096;
const MAXIMUM_MEDIA_TYPE_LENGTH = 255;
const MAXIMUM_LINK_COUNT = 256;
const CHUNK_SIZE = 1024 * 1024;
const MAXIMUM_SIZE_BYTES = 250 * 1024 * 1024;
const MINIMUM_UNIX_MILLISECONDS = -62135596800000;
const MAXIMUM_UNIX_MILLISECONDS = 253402300799999;
const decoder = new TextDecoder("utf-8", { fatal: true });

function invalidPayload() { return new Error("Invalid PocketVault vault document payload."); }

function requireBytes(value, name, length = null) {
    if (!(value instanceof Uint8Array) || (length !== null && value.length !== length)) {
        throw new TypeError(`${name} is invalid.`);
    }
}

function identifierToGuid(bytes) {
    requireBytes(bytes, "PocketVault DocumentId", IDENTIFIER_SIZE);
    if (bytes.every(byte => byte === 0)) { throw invalidPayload(); }
    const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

function requireGuidString(value) {
    if (typeof value !== "string" || !GUID_PATTERN.test(value.toLowerCase())) { throw invalidPayload(); }
    return value.toLowerCase();
}

function requireString(value, maximum) {
    if (typeof value !== "string" || value.length > maximum) { throw invalidPayload(); }
    return value;
}

function requireExactProperties(payload) {
    const expected = [
        "documentId", "contentId", "fileName", "description", "mediaType", "sizeBytes",
        "contentSha256", "totalChunks", "createdUtc", "updatedUtc", "linkedEntryIds",
        "ciphertextBytes", "pad"
    ];
    const actual = Object.keys(payload);
    if (actual.length !== expected.length || actual.some(name => !expected.includes(name))) {
        throw invalidPayload();
    }
}

function requireUnixMilliseconds(value) {
    if (!Number.isSafeInteger(value) || value < MINIMUM_UNIX_MILLISECONDS || value > MAXIMUM_UNIX_MILLISECONDS) {
        throw invalidPayload();
    }
    return value;
}

function chunkCountFor(sizeBytes) {
    return sizeBytes <= 0 ? 0 : Math.ceil(sizeBytes / CHUNK_SIZE);
}

function requireSha256(value) {
    if (typeof value !== "string" || !/^[0-9A-Fa-f]{64}$/.test(value)) { throw invalidPayload(); }
    const bytes = new Uint8Array(32);
    for (let index = 0; index < 32; index++) {
        bytes[index] = Number.parseInt(value.slice(index * 2, index * 2 + 2), 16);
    }
    return bytes;
}

function requireLinkedEntryIds(value) {
    if (!Array.isArray(value) || value.length > MAXIMUM_LINK_COUNT) { throw invalidPayload(); }
    const ids = value.map(requireGuidString);
    if (new Set(ids).size !== ids.length) { throw invalidPayload(); }
    return Object.freeze(ids);
}

// Mirrors the Desktop VaultDocumentPayloadCodec: this is the "documents" metadata record — name,
// description, media type, hashes, and up to 256 linked entry ids — never the content bytes, which
// live behind their own header/chunk envelopes (see document-encryption.js).
export function decodeVaultDocumentPayload(plaintext, expectedDocumentId) {
    requireBytes(plaintext, "PocketVault vault document plaintext");
    requireBytes(expectedDocumentId, "PocketVault expected DocumentId", IDENTIFIER_SIZE);
    if (plaintext.length === 0) { throw invalidPayload(); }

    let json;
    let payload;
    try {
        json = decoder.decode(plaintext);
        payload = JSON.parse(json);
    } catch {
        throw invalidPayload();
    } finally {
        json = null;
    }

    if (payload === null || typeof payload !== "object" || Array.isArray(payload)) {
        throw invalidPayload();
    }
    requireExactProperties(payload);

    const documentId = identifierToGuid(expectedDocumentId);
    if (typeof payload.documentId !== "string" || payload.documentId.toLowerCase() !== documentId) {
        throw invalidPayload();
    }

    const contentId = requireGuidString(payload.contentId);

    const fileName = requireString(payload.fileName, MAXIMUM_FILE_NAME_LENGTH);
    if (fileName.length === 0 || fileName.includes("/") || fileName.includes("\\") || fileName.includes(":")) {
        throw invalidPayload();
    }

    let description = null;
    if (payload.description !== null) {
        description = requireString(payload.description, MAXIMUM_DESCRIPTION_LENGTH);
    }

    const mediaType = requireString(payload.mediaType, MAXIMUM_MEDIA_TYPE_LENGTH);
    if (mediaType.length === 0) { throw invalidPayload(); }

    if (!Number.isSafeInteger(payload.sizeBytes) || payload.sizeBytes < 0 || payload.sizeBytes > MAXIMUM_SIZE_BYTES) {
        throw invalidPayload();
    }

    const contentSha256 = requireSha256(payload.contentSha256);

    if (!Number.isSafeInteger(payload.totalChunks) || payload.totalChunks !== chunkCountFor(payload.sizeBytes)) {
        throw invalidPayload();
    }

    const linkedEntryIds = requireLinkedEntryIds(payload.linkedEntryIds);

    if (!Number.isSafeInteger(payload.ciphertextBytes) || payload.ciphertextBytes < 0) {
        throw invalidPayload();
    }

    if (payload.pad !== null && typeof payload.pad !== "string") { throw invalidPayload(); }

    return Object.freeze({
        documentId,
        contentId,
        fileName,
        description,
        mediaType,
        sizeBytes: payload.sizeBytes,
        contentSha256,
        totalChunks: payload.totalChunks,
        createdUtc: requireUnixMilliseconds(payload.createdUtc),
        updatedUtc: requireUnixMilliseconds(payload.updatedUtc),
        linkedEntryIds,
        ciphertextBytes: payload.ciphertextBytes
    });
}
