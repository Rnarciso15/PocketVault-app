// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { EnvelopePurpose } from "../envelopes/envelope.js";

const IDENTIFIER_SIZE = 16;
const ENVELOPE_HEADER_SIZE = 66;
const NONCE_SIZE = 12;
const TAG_SIZE = 16;
const MAXIMUM_CIPHERTEXT_SIZE = 64 * 1024;
const VAULT_DOCUMENT_BINDING_VERSION = 1;
const LIMITS = Object.freeze({
    fileName: 260,
    description: 4096,
    mediaType: 255,
    linkCount: 256
});
const CHUNK_SIZE = 1024 * 1024;
const MAXIMUM_SIZE_BYTES = 250 * 1024 * 1024;
const BUCKETS = Object.freeze([2048, 4096, 8192, 16384]);
const LARGEST_BUCKET = 16384;
const encoder = new TextEncoder();
const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

function invalidDocument() {
    throw new Error("Invalid PocketVault vault document.");
}

function requireIdentifier(value, name) {
    if (!(value instanceof Uint8Array) || value.length !== IDENTIFIER_SIZE ||
        value.every(byte => byte === 0)) {
        throw new TypeError(`${name} is invalid.`);
    }
}

function requireHeader(header) {
    if (header === null || typeof header !== "object") {
        throw new TypeError("PocketVault vault header is required.");
    }

    requireIdentifier(header.vaultId, "PocketVault VaultId");
    requireIdentifier(header.vaultKeyId, "PocketVault VaultKeyId");
}

function identifierToGuid(bytes) {
    requireIdentifier(bytes, "PocketVault DocumentId");
    const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

function requireGuidString(value) {
    if (typeof value !== "string" || !GUID_PATTERN.test(value.toLowerCase())) { invalidDocument(); }
    return value.toLowerCase();
}

function requireString(value, limit) {
    if (typeof value !== "string" || value.length > limit) { invalidDocument(); }
    return value;
}

function requireExactProperties(document) {
    const expected = [
        "documentId", "contentId", "fileName", "description", "mediaType", "sizeBytes",
        "contentSha256", "totalChunks", "createdUtc", "updatedUtc", "linkedEntryIds", "ciphertextBytes"
    ];
    const actual = Object.keys(document);
    if (actual.length !== expected.length || actual.some(name => !expected.includes(name))) {
        invalidDocument();
    }
}

function chunkCountFor(sizeBytes) {
    return sizeBytes <= 0 ? 0 : Math.ceil(sizeBytes / CHUNK_SIZE);
}

function sha256ToHex(bytes) {
    if (!(bytes instanceof Uint8Array) || bytes.length !== 32) { invalidDocument(); }
    return Array.from(bytes, byte => byte.toString(16).padStart(2, "0").toUpperCase()).join("");
}

function requireLinkedEntryIds(value) {
    if (!Array.isArray(value) || value.length > LIMITS.linkCount) { invalidDocument(); }
    const ids = value.map(requireGuidString);
    if (new Set(ids).size !== ids.length) { invalidDocument(); }
    return ids;
}

// System.Text.Json's default JavaScriptEncoder deliberately differs from JSON.stringify: it escapes
// all non-ASCII characters and HTML-sensitive ASCII. VaultDocumentMetadata ciphertext authenticates
// these exact UTF-8 bytes, so this mirrors the existing Desktop codec (see vault-entry-encryption.js,
// which does the same for VaultEntry) instead of choosing a browser-specific JSON format.
function escapeSystemTextJsonString(value) {
    let result = "";
    for (let index = 0; index < value.length; index++) {
        const code = value.charCodeAt(index);
        switch (code) {
            case 0x08: result += "\\b"; break;
            case 0x09: result += "\\t"; break;
            case 0x0a: result += "\\n"; break;
            case 0x0c: result += "\\f"; break;
            case 0x0d: result += "\\r"; break;
            case 0x22: case 0x26: case 0x27: case 0x2b:
            case 0x3c: case 0x3e: case 0x60:
                result += `\\u${code.toString(16).padStart(4, "0").toUpperCase()}`;
                break;
            case 0x5c: result += "\\\\"; break;
            default:
                if (code < 0x20 || code > 0x7e) {
                    result += `\\u${code.toString(16).padStart(4, "0").toUpperCase()}`;
                } else {
                    result += String.fromCharCode(code);
                }
                break;
        }
    }
    return result;
}

function serializePayload(document, pad) {
    const text = value => `"${escapeSystemTextJsonString(value)}"`;
    const description = document.description === null ? "null" : text(document.description);
    const links = `[${document.linkedEntryIds.map(text).join(",")}]`;
    const padding = pad === null ? "null" : `"${pad}"`;
    return `{"documentId":"${document.documentId}","contentId":"${document.contentId}",` +
        `"fileName":${text(document.fileName)},"description":${description},` +
        `"mediaType":${text(document.mediaType)},"sizeBytes":${document.sizeBytes},` +
        `"contentSha256":${text(sha256ToHex(document.contentSha256))},"totalChunks":${document.totalChunks},` +
        `"createdUtc":${document.createdUtc},"updatedUtc":${document.updatedUtc},` +
        `"linkedEntryIds":${links},"ciphertextBytes":${document.ciphertextBytes},"pad":${padding}}`;
}

function bucket(length) {
    for (const size of BUCKETS) {
        if (length <= size) { return size; }
    }
    return Math.ceil(length / LARGEST_BUCKET) * LARGEST_BUCKET;
}

function validateDocument(documentId, document) {
    requireIdentifier(documentId, "PocketVault DocumentId");
    if (document === null || typeof document !== "object" || Array.isArray(document)) {
        invalidDocument();
    }
    requireExactProperties(document);

    if (document.documentId !== identifierToGuid(documentId)) { invalidDocument(); }
    requireGuidString(document.contentId);

    const fileName = requireString(document.fileName, LIMITS.fileName);
    if (fileName.length === 0 || fileName.includes("/") || fileName.includes("\\") || fileName.includes(":")) {
        invalidDocument();
    }

    if (document.description !== null) { requireString(document.description, LIMITS.description); }

    const mediaType = requireString(document.mediaType, LIMITS.mediaType);
    if (mediaType.length === 0) { invalidDocument(); }

    if (!Number.isSafeInteger(document.sizeBytes) || document.sizeBytes < 0 || document.sizeBytes > MAXIMUM_SIZE_BYTES) {
        invalidDocument();
    }

    if (!(document.contentSha256 instanceof Uint8Array) || document.contentSha256.length !== 32) {
        invalidDocument();
    }

    if (!Number.isSafeInteger(document.totalChunks) || document.totalChunks !== chunkCountFor(document.sizeBytes)) {
        invalidDocument();
    }

    requireLinkedEntryIds(document.linkedEntryIds);

    if (!Number.isSafeInteger(document.ciphertextBytes) || document.ciphertextBytes < 0) {
        invalidDocument();
    }
}

// This is deliberately a document-metadata-only serializer: name, description, media type, hashes
// and links, never the content bytes. It mirrors serializeVaultEntryPayload for the write side of
// the "documents" record type.
export function serializeVaultDocumentPayload(documentId, document) {
    validateDocument(documentId, document);
    let bare = encoder.encode(serializePayload(document, null));
    const target = bucket(bare.length);
    let paddingLength = Math.max(0, target - bare.length);

    for (let attempt = 0; attempt < 4 && paddingLength > 0; attempt++) {
        const candidate = encoder.encode(serializePayload(document, " ".repeat(paddingLength)));
        if (candidate.length === target) {
            bare.fill(0);
            return candidate;
        }
        if (candidate.length > target) {
            paddingLength -= candidate.length - target;
            candidate.fill(0);
            if (paddingLength <= 0) { return bare; }
            continue;
        }
        paddingLength += target - candidate.length;
        candidate.fill(0);
    }

    return bare;
}

// Exported for the frozen-vector test only as a typed VaultDocumentMetadata context builder. It
// does not accept a caller-selected nonce, purpose, or arbitrary AAD.
export function createVaultDocumentAssociatedData(header, documentId, ciphertextLength) {
    requireHeader(header);
    requireIdentifier(documentId, "PocketVault DocumentId");
    if (!Number.isInteger(ciphertextLength) || ciphertextLength < 0 ||
        ciphertextLength > MAXIMUM_CIPHERTEXT_SIZE) {
        throw new TypeError("Vault document ciphertext length is invalid.");
    }

    const aad = new Uint8Array(ENVELOPE_HEADER_SIZE);
    aad.set([0x50, 0x56, 0x4c, 0x54, 2, EnvelopePurpose.VaultDocumentMetadata, 1, 0]);
    aad.set(header.vaultKeyId, 8);
    new DataView(aad.buffer).setUint32(24, VAULT_DOCUMENT_BINDING_VERSION, false);
    aad.set(documentId, 28);
    aad[44] = NONCE_SIZE;
    aad[45] = TAG_SIZE;
    new DataView(aad.buffer).setUint32(46, ciphertextLength, false);
    aad.set(header.vaultId, 50);
    return aad;
}

function serializeEnvelope(aad, nonce, ciphertextAndTag) {
    const result = new Uint8Array(ENVELOPE_HEADER_SIZE + NONCE_SIZE + ciphertextAndTag.length);
    result.set(aad, 0);
    result.set(nonce, ENVELOPE_HEADER_SIZE);
    result.set(ciphertextAndTag, ENVELOPE_HEADER_SIZE + NONCE_SIZE);
    return result;
}

// BrowserVaultSession is the only production caller. It owns the non-extractable CryptoKey and
// this operation gets its nonce internally from Web Crypto CSPRNG.
export async function encryptVaultDocumentWithCryptoKey(cryptoKey, header, documentId, document) {
    let plaintext = null;
    let aad = null;
    let nonce = null;
    let encrypted = null;

    try {
        plaintext = serializeVaultDocumentPayload(documentId, document);
        aad = createVaultDocumentAssociatedData(header, documentId, plaintext.length);
        nonce = crypto.getRandomValues(new Uint8Array(NONCE_SIZE));
        encrypted = new Uint8Array(await crypto.subtle.encrypt({
            name: "AES-GCM",
            iv: nonce,
            additionalData: aad,
            tagLength: TAG_SIZE * 8
        }, cryptoKey, plaintext));

        if (encrypted.length !== plaintext.length + TAG_SIZE) {
            throw new Error("Invalid PocketVault vault document encryption result.");
        }

        return serializeEnvelope(aad, nonce, encrypted);
    } finally {
        if (plaintext instanceof Uint8Array) { plaintext.fill(0); }
        if (aad instanceof Uint8Array) { aad.fill(0); }
        if (nonce instanceof Uint8Array) { nonce.fill(0); }
        if (encrypted instanceof Uint8Array) { encrypted.fill(0); }
    }
}
