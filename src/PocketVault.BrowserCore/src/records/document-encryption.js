// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// A document's own crypto (ADR-0036, F7): the header (identifiers, sizes, the plaintext's SHA-256,
// the content key's salt) and each 1 MiB block, sealed exactly like PvDocFormat.cs on the Desktop —
// the format oracle this mirrors, not a design invented here.
//
// Two keys are in play, and they are never the same one. The header is sealed with the vault key
// itself, because the content key's own salt lives inside the header — reading the header has to
// work before a content key can exist at all. Every block is sealed with a key derived for this
// content alone (HKDF-SHA256 over the vault key, with a random salt and an info string that binds
// the vault, document and content identities), so a content moved to another vault or presented as
// a different one derives the wrong key and never reads.
//
// The envelope on the wire is the same PVLT format entries and notes use (parseEnvelope in
// envelope.js), but the bytes actually authenticated by AES-GCM are not just that 66-byte header:
// PvDocFormat additionally authenticates the vault/document/content identifiers, and every block
// additionally authenticates its own index, the total block count, and the plaintext's total size —
// so a block cannot be replayed at another index, truncated, or borrowed from a different upload.
// That extra data is never stored in the envelope; whoever reads it back reconstructs it from context
// they already have, exactly as this module's own decrypt functions do.
import { EnvelopePurpose, parseEnvelope } from "../envelopes/envelope.js";

const IDENTIFIER_SIZE = 16;
const ENVELOPE_HEADER_SIZE = 66;
const NONCE_SIZE = 12;
const TAG_SIZE = 16;
const TAG_LENGTH_BITS = TAG_SIZE * 8;
const MAXIMUM_CIPHERTEXT_SIZE = 1024 * 1024;
const HEADER_PAYLOAD_SIZE = 16 + 16 + 4 + 4 + 8 + 32 + 32;
const HASH_SIZE = 32;
const SALT_SIZE = 32;

// DocumentPolicy.ContentSchemaVersion on the Desktop: every content today is schema 1, and this
// module only ever derives or seals one.
const CONTENT_SCHEMA_VERSION = 1;

// PvDocFormat.DerivationLabel, byte for byte.
const DERIVATION_LABEL = new TextEncoder().encode("pocketvault/document/v1");

function invalidDocument(detail) {
    throw new Error(`Invalid PocketVault document${detail ? `: ${detail}` : "."}`);
}

function requireIdentifier(value, name) {
    if (!(value instanceof Uint8Array) || value.length !== IDENTIFIER_SIZE || value.every(byte => byte === 0)) {
        throw new TypeError(`${name} is invalid.`);
    }
}

function requireFixedBytes(value, length, name) {
    if (!(value instanceof Uint8Array) || value.length !== length) {
        throw new TypeError(`${name} must be exactly ${length} bytes.`);
    }
}

function requireCiphertextLength(value) {
    if (!Number.isInteger(value) || value < 0 || value > MAXIMUM_CIPHERTEXT_SIZE) {
        throw new TypeError("PocketVault document ciphertext length is invalid.");
    }
}

function identifiersEqual(left, right) {
    if (left.length !== right.length) { return false; }
    let difference = 0;
    for (let index = 0; index < left.length; index++) { difference |= left[index] ^ right[index]; }
    return difference === 0;
}

// ---- deriving this content's key -------------------------------------------------------------

/// Mirrors PvDocFormat.DeriveContentKey. `vaultKeyForDerivation` must already be a non-extractable
/// CryptoKey imported for HKDF (never the AES-GCM one entries and notes use — WebCrypto will not let
/// a key do both), and the result comes back as its own non-extractable AES-256-GCM CryptoKey: the
/// derived key's raw bytes never exist in this module at all, only inside WebCrypto.
export async function deriveDocumentContentKey(vaultKeyForDerivation, vaultId, documentId, contentId, salt) {
    requireIdentifier(vaultId, "PocketVault VaultId");
    requireIdentifier(documentId, "PocketVault DocumentId");
    requireIdentifier(contentId, "PocketVault ContentId");
    requireFixedBytes(salt, SALT_SIZE, "PocketVault content key salt");

    const info = new Uint8Array(DERIVATION_LABEL.length + IDENTIFIER_SIZE * 3);
    info.set(DERIVATION_LABEL, 0);
    info.set(vaultId, DERIVATION_LABEL.length);
    info.set(documentId, DERIVATION_LABEL.length + IDENTIFIER_SIZE);
    info.set(contentId, DERIVATION_LABEL.length + IDENTIFIER_SIZE * 2);

    return crypto.subtle.deriveKey(
        { name: "HKDF", hash: "SHA-256", salt, info },
        vaultKeyForDerivation,
        { name: "AES-GCM", length: 256 },
        false,
        ["encrypt", "decrypt"]
    );
}

// ---- the header's plaintext (DocumentContentHeader, serialized like SerializeHeader) ------------

export function serializeDocumentHeaderPayload(header) {
    if (header === null || typeof header !== "object") { invalidDocument("header is required"); }
    requireIdentifier(header.documentId, "PocketVault DocumentId");
    requireIdentifier(header.contentId, "PocketVault ContentId");
    if (!Number.isInteger(header.totalChunks) || header.totalChunks < 0) { invalidDocument("totalChunks"); }
    if (!Number.isInteger(header.chunkSize) || header.chunkSize <= 0) { invalidDocument("chunkSize"); }
    if (!Number.isSafeInteger(header.totalPlaintextBytes) || header.totalPlaintextBytes < 0) { invalidDocument("totalPlaintextBytes"); }
    requireFixedBytes(header.plaintextSha256, HASH_SIZE, "PocketVault plaintext SHA-256");
    requireFixedBytes(header.contentKeySalt, SALT_SIZE, "PocketVault content key salt");

    const bytes = new Uint8Array(HEADER_PAYLOAD_SIZE);
    bytes.set(header.documentId, 0);
    bytes.set(header.contentId, 16);
    const view = new DataView(bytes.buffer);
    view.setInt32(32, header.totalChunks, false);
    view.setInt32(36, header.chunkSize, false);
    view.setBigInt64(40, BigInt(header.totalPlaintextBytes), false);
    bytes.set(header.plaintextSha256, 48);
    bytes.set(header.contentKeySalt, 80);
    return bytes;
}

export function deserializeDocumentHeaderPayload(bytes) {
    if (!(bytes instanceof Uint8Array) || bytes.length !== HEADER_PAYLOAD_SIZE) { invalidDocument("header has the wrong size"); }
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.length);
    const totalChunks = view.getInt32(32, false);
    const chunkSize = view.getInt32(36, false);
    const totalPlaintextBytes = view.getBigInt64(40, false);
    if (totalChunks < 0 || chunkSize <= 0 || totalPlaintextBytes < 0n) { invalidDocument("header has impossible values"); }
    return Object.freeze({
        documentId: bytes.slice(0, 16),
        contentId: bytes.slice(16, 32),
        totalChunks,
        chunkSize,
        totalPlaintextBytes: Number(totalPlaintextBytes),
        plaintextSha256: bytes.slice(48, 80),
        contentKeySalt: bytes.slice(80, 112)
    });
}

// ---- associated data ----------------------------------------------------------------------------
// Both functions return the FULL bytes AES-GCM authenticates: the 66-byte envelope header PvDocFormat
// shares with every other envelope purpose, followed by the extra identifiers (and, for a block, its
// index and the upload's totals) that only a document's own AAD carries. Only the first 66 bytes are
// ever written to the wire (serializeEnvelope below); a reader reconstructs the rest from what it
// already knows, the same way the Desktop's own reader does.

function envelopeHeader(purpose, keyAndRecordId, vaultId, ciphertextLength) {
    requireCiphertextLength(ciphertextLength);
    const header = new Uint8Array(ENVELOPE_HEADER_SIZE);
    header.set([0x50, 0x56, 0x4c, 0x54, 2, purpose, 1, 0]);
    header.set(keyAndRecordId, 8);
    const view = new DataView(header.buffer);
    view.setUint32(24, CONTENT_SCHEMA_VERSION, false);
    header.set(keyAndRecordId, 28);
    header[44] = NONCE_SIZE;
    header[45] = TAG_SIZE;
    view.setUint32(46, ciphertextLength, false);
    header.set(vaultId, 50);
    return header;
}

/// Exported for the frozen-vector test only, like createVaultEntryAssociatedData: not a caller-chosen
/// AAD, a fixed function of the document's own identity (PvDocFormat.HeaderAssociatedData).
export function createDocumentHeaderAssociatedData(vaultId, documentId, contentId, ciphertextLength) {
    requireIdentifier(vaultId, "PocketVault VaultId");
    requireIdentifier(documentId, "PocketVault DocumentId");
    requireIdentifier(contentId, "PocketVault ContentId");
    const header = envelopeHeader(EnvelopePurpose.VaultDocumentHeader, contentId, vaultId, ciphertextLength);
    const aad = new Uint8Array(ENVELOPE_HEADER_SIZE + IDENTIFIER_SIZE * 3);
    aad.set(header, 0);
    aad.set(vaultId, ENVELOPE_HEADER_SIZE);
    aad.set(documentId, ENVELOPE_HEADER_SIZE + IDENTIFIER_SIZE);
    aad.set(contentId, ENVELOPE_HEADER_SIZE + IDENTIFIER_SIZE * 2);
    return aad;
}

/// Exported for the frozen-vector test only, like createDocumentHeaderAssociatedData
/// (PvDocFormat.ChunkAssociatedData).
export function createDocumentChunkAssociatedData(vaultId, documentId, contentId, chunkIndex, totalChunks, totalPlaintextBytes, ciphertextLength) {
    requireIdentifier(vaultId, "PocketVault VaultId");
    requireIdentifier(documentId, "PocketVault DocumentId");
    requireIdentifier(contentId, "PocketVault ContentId");
    if (!Number.isInteger(chunkIndex) || chunkIndex < 0) { invalidDocument("chunkIndex"); }
    if (!Number.isInteger(totalChunks) || totalChunks < 1) { invalidDocument("totalChunks"); }
    if (!Number.isSafeInteger(totalPlaintextBytes) || totalPlaintextBytes < 1) { invalidDocument("totalPlaintextBytes"); }

    const header = envelopeHeader(EnvelopePurpose.VaultDocumentChunk, contentId, vaultId, ciphertextLength);
    const extra = new Uint8Array(IDENTIFIER_SIZE * 3 + 4 + 4 + 8);
    extra.set(vaultId, 0);
    extra.set(documentId, IDENTIFIER_SIZE);
    extra.set(contentId, IDENTIFIER_SIZE * 2);
    const view = new DataView(extra.buffer);
    view.setInt32(IDENTIFIER_SIZE * 3, chunkIndex, false);
    view.setInt32(IDENTIFIER_SIZE * 3 + 4, totalChunks, false);
    view.setBigInt64(IDENTIFIER_SIZE * 3 + 8, BigInt(totalPlaintextBytes), false);

    const aad = new Uint8Array(header.length + extra.length);
    aad.set(header, 0);
    aad.set(extra, header.length);
    return aad;
}

function serializeEnvelope(aad, nonce, ciphertextAndTag) {
    const result = new Uint8Array(ENVELOPE_HEADER_SIZE + nonce.length + ciphertextAndTag.length);
    result.set(aad.subarray(0, ENVELOPE_HEADER_SIZE), 0);
    result.set(nonce, ENVELOPE_HEADER_SIZE);
    result.set(ciphertextAndTag, ENVELOPE_HEADER_SIZE + nonce.length);
    return result;
}

// ---- the header envelope: sealed with the vault key ----------------------------------------------

export async function encryptDocumentHeaderWithCryptoKey(vaultKeyCryptoKey, vaultId, documentId, contentId, header) {
    let plaintext = null, aad = null, nonce = null, encrypted = null;
    try {
        plaintext = serializeDocumentHeaderPayload(header);
        aad = createDocumentHeaderAssociatedData(vaultId, documentId, contentId, plaintext.length);
        nonce = crypto.getRandomValues(new Uint8Array(NONCE_SIZE));
        encrypted = new Uint8Array(await crypto.subtle.encrypt(
            { name: "AES-GCM", iv: nonce, additionalData: aad, tagLength: TAG_LENGTH_BITS }, vaultKeyCryptoKey, plaintext));
        if (encrypted.length !== plaintext.length + TAG_SIZE) { invalidDocument("encryption result"); }
        return serializeEnvelope(aad, nonce, encrypted);
    } finally {
        if (plaintext instanceof Uint8Array) { plaintext.fill(0); }
        if (aad instanceof Uint8Array) { aad.fill(0); }
        if (nonce instanceof Uint8Array) { nonce.fill(0); }
        if (encrypted instanceof Uint8Array) { encrypted.fill(0); }
    }
}

export async function decryptDocumentHeaderWithCryptoKey(vaultKeyCryptoKey, vaultId, documentId, contentId, envelopeBytes) {
    requireIdentifier(vaultId, "PocketVault VaultId");
    requireIdentifier(documentId, "PocketVault DocumentId");
    requireIdentifier(contentId, "PocketVault ContentId");

    const parsed = parseEnvelope(envelopeBytes, { purpose: EnvelopePurpose.VaultDocumentHeader, bindingVersion: CONTENT_SCHEMA_VERSION });
    if (!identifiersEqual(parsed.keyId, contentId) || !identifiersEqual(parsed.recordId, contentId) || !identifiersEqual(parsed.vaultId, vaultId)) {
        throw new Error("PocketVault document header does not match the expected identity.");
    }

    const aad = createDocumentHeaderAssociatedData(vaultId, documentId, contentId, parsed.ciphertext.length);
    const encrypted = new Uint8Array(parsed.ciphertext.length + parsed.tag.length);
    encrypted.set(parsed.ciphertext, 0);
    encrypted.set(parsed.tag, parsed.ciphertext.length);
    let plaintext = null;
    try {
        plaintext = new Uint8Array(await crypto.subtle.decrypt(
            { name: "AES-GCM", iv: parsed.nonce, additionalData: aad, tagLength: TAG_LENGTH_BITS }, vaultKeyCryptoKey, encrypted));
        return deserializeDocumentHeaderPayload(plaintext);
    } finally {
        aad.fill(0);
        encrypted.fill(0);
        if (plaintext instanceof Uint8Array && plaintext.length !== HEADER_PAYLOAD_SIZE) { plaintext.fill(0); }
    }
}

// ---- a block: sealed with the content key ---------------------------------------------------------

export async function encryptDocumentChunkWithCryptoKey(contentKeyCryptoKey, vaultId, documentId, contentId, chunkIndex, totalChunks, totalPlaintextBytes, plaintext) {
    if (!(plaintext instanceof Uint8Array) || plaintext.length === 0) { invalidDocument("chunk is empty"); }
    let aad = null, nonce = null, encrypted = null;
    try {
        aad = createDocumentChunkAssociatedData(vaultId, documentId, contentId, chunkIndex, totalChunks, totalPlaintextBytes, plaintext.length);
        nonce = crypto.getRandomValues(new Uint8Array(NONCE_SIZE));
        encrypted = new Uint8Array(await crypto.subtle.encrypt(
            { name: "AES-GCM", iv: nonce, additionalData: aad, tagLength: TAG_LENGTH_BITS }, contentKeyCryptoKey, plaintext));
        if (encrypted.length !== plaintext.length + TAG_SIZE) { invalidDocument("encryption result"); }
        return serializeEnvelope(aad, nonce, encrypted);
    } finally {
        if (aad instanceof Uint8Array) { aad.fill(0); }
        if (nonce instanceof Uint8Array) { nonce.fill(0); }
        if (encrypted instanceof Uint8Array) { encrypted.fill(0); }
    }
}

export async function decryptDocumentChunkWithCryptoKey(contentKeyCryptoKey, vaultId, documentId, contentId, chunkIndex, totalChunks, totalPlaintextBytes, envelopeBytes) {
    requireIdentifier(vaultId, "PocketVault VaultId");
    requireIdentifier(documentId, "PocketVault DocumentId");
    requireIdentifier(contentId, "PocketVault ContentId");

    const parsed = parseEnvelope(envelopeBytes, { purpose: EnvelopePurpose.VaultDocumentChunk, bindingVersion: CONTENT_SCHEMA_VERSION });
    if (!identifiersEqual(parsed.keyId, contentId) || !identifiersEqual(parsed.recordId, contentId) || !identifiersEqual(parsed.vaultId, vaultId)) {
        throw new Error("PocketVault document chunk does not match the expected identity.");
    }

    const aad = createDocumentChunkAssociatedData(vaultId, documentId, contentId, chunkIndex, totalChunks, totalPlaintextBytes, parsed.ciphertext.length);
    const encrypted = new Uint8Array(parsed.ciphertext.length + parsed.tag.length);
    encrypted.set(parsed.ciphertext, 0);
    encrypted.set(parsed.tag, parsed.ciphertext.length);
    try {
        return new Uint8Array(await crypto.subtle.decrypt(
            { name: "AES-GCM", iv: parsed.nonce, additionalData: aad, tagLength: TAG_LENGTH_BITS }, contentKeyCryptoKey, encrypted));
    } finally {
        aad.fill(0);
        encrypted.fill(0);
    }
}
