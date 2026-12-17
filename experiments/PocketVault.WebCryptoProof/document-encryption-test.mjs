// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { webcrypto } from "node:crypto";
import {
    deriveDocumentContentKey, serializeDocumentHeaderPayload, deserializeDocumentHeaderPayload,
    createDocumentHeaderAssociatedData, createDocumentChunkAssociatedData,
    encryptDocumentHeaderWithCryptoKey, decryptDocumentHeaderWithCryptoKey,
    encryptDocumentChunkWithCryptoKey, decryptDocumentChunkWithCryptoKey
} from "../../src/PocketVault.BrowserCore/src/records/document-encryption.js";
import { EnvelopePurpose } from "../../src/PocketVault.BrowserCore/src/envelopes/envelope.js";

if (!globalThis.crypto) { globalThis.crypto = webcrypto; }

const hex = value => Uint8Array.from(value.match(/.{2}/g).map(byte => Number.parseInt(byte, 16)));
const base64 = value => Uint8Array.from(Buffer.from(value, "base64"));

// A frozen vector generated once from the real Desktop code (PvDocFormat.DeriveContentKey,
// HeaderAssociatedData, ChunkAssociatedData, AesGcmCryptoService's own AAD construction, and raw
// AesGcm with fixed nonces standing in for its usual random one) — the same recipe as the existing
// VaultEntry/VaultNote frozen vectors. WebDocumentCryptoInteroperabilityTests.cs decrypts the exact
// same bytes through the real Desktop primitives.
const VAULT_KEY = hex("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
const VAULT_ID = hex("00112233445566778899AABBCCDDEEFF");
const DOCUMENT_ID = hex("B1C2D3E4F5061728394A5B6C7D8E9F01");
const CONTENT_ID = hex("C1D2E3F405162738495A6B7C8D9EA1B2");
const CONTENT_KEY_SALT = hex("101112131415161718191A1B1C1D1E1F202122232425262728292A2B2C2D2EFF");
const HEADER_NONCE = hex("AABBCCDDEEFF001122334455");
const CHUNK_NONCE = hex("102030405060708090A0B0C0");
const CHUNK_PLAINTEXT = new TextEncoder().encode("PocketVault synthetic document chunk 0 — café €");
const CHUNK_SHA256_HEX = "05DB2DB30AC5A436964444327F3B774E9744F7104A0A1C8472F338F3383DB80B".toLowerCase();
const HEADER_ENVELOPE = base64("UFZMVAIKAQDB0uP0BRYnOElaa3yNnqGyAAAAAcHS4/QFFic4SVprfI2eobIMEAAAAHAAESIzRFVmd4iZqrvM3e7/qrvM3e7/ABEiM0RVphNiSaJjhfpkHidyvm6unMLuFbKaQxpuQmotvCQt5DNv2ZMufFUcsrzyBl5wxGdXMB41VgucwbxZX13YrGWwLtGKe4+AZWAdE1WiNjmKwd2Azv/UbyYoHKyRAJhdXPAjkWLTjKgv5kcE53L14VPoplV9n07G0TQiT5rktvDiOlk=");
const CHUNK_ENVELOPE = base64("UFZMVAILAQDB0uP0BRYnOElaa3yNnqGyAAAAAcHS4/QFFic4SVprfI2eobIMEAAAADQAESIzRFVmd4iZqrvM3e7/ECAwQFBgcICQoLDAJ8vdQ93/tgUARmrcr0XBD+dcVQDXQctOhF9bSak3VNiluGCcGncSPGmKk+80PGvpnhoyheJquHirSwFhUb3PbFTJwZM=");
const TOTAL_CHUNKS = 1;
const CHUNK_SIZE = 1024 * 1024;
const TOTAL_PLAINTEXT_BYTES = CHUNK_PLAINTEXT.length;

async function importVaultKeyForEncryption() {
    return crypto.subtle.importKey("raw", VAULT_KEY, { name: "AES-GCM" }, false, ["encrypt", "decrypt"]);
}
async function importVaultKeyForDerivation() {
    return crypto.subtle.importKey("raw", VAULT_KEY, "HKDF", false, ["deriveKey"]);
}

let plaintext, aad, encrypted, header, derivation, contentKey, chunkPlaintext, decoded;
try {
    // ---- decrypting the frozen header and chunk envelopes, exactly as the Desktop produced them ----
    const vaultKeyForDecrypt = await importVaultKeyForEncryption();
    header = await decryptDocumentHeaderWithCryptoKey(vaultKeyForDecrypt, VAULT_ID, DOCUMENT_ID, CONTENT_ID, HEADER_ENVELOPE);
    assert.deepEqual(header.documentId, DOCUMENT_ID);
    assert.deepEqual(header.contentId, CONTENT_ID);
    assert.equal(header.totalChunks, TOTAL_CHUNKS);
    assert.equal(header.chunkSize, CHUNK_SIZE);
    assert.equal(header.totalPlaintextBytes, TOTAL_PLAINTEXT_BYTES);
    assert.equal(Buffer.from(header.plaintextSha256).toString("hex"), CHUNK_SHA256_HEX);
    assert.deepEqual(header.contentKeySalt, CONTENT_KEY_SALT);

    derivation = await importVaultKeyForDerivation();
    contentKey = await deriveDocumentContentKey(derivation, VAULT_ID, DOCUMENT_ID, CONTENT_ID, header.contentKeySalt);
    chunkPlaintext = await decryptDocumentChunkWithCryptoKey(
        contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, CHUNK_ENVELOPE);
    assert.deepEqual(chunkPlaintext, CHUNK_PLAINTEXT);

    // ---- reproducing the exact same bytes with a fixed nonce, the same way the browser would encrypt ----
    plaintext = serializeDocumentHeaderPayload({
        documentId: DOCUMENT_ID, contentId: CONTENT_ID, totalChunks: TOTAL_CHUNKS, chunkSize: CHUNK_SIZE,
        totalPlaintextBytes: TOTAL_PLAINTEXT_BYTES, plaintextSha256: hex(CHUNK_SHA256_HEX), contentKeySalt: CONTENT_KEY_SALT
    });
    aad = createDocumentHeaderAssociatedData(VAULT_ID, DOCUMENT_ID, CONTENT_ID, plaintext.length);
    encrypted = new Uint8Array(await crypto.subtle.encrypt(
        { name: "AES-GCM", iv: HEADER_NONCE, additionalData: aad, tagLength: 128 }, vaultKeyForDecrypt, plaintext));
    const rebuiltHeaderEnvelope = new Uint8Array(66 + HEADER_NONCE.length + encrypted.length);
    rebuiltHeaderEnvelope.set(aad.subarray(0, 66), 0);
    rebuiltHeaderEnvelope.set(HEADER_NONCE, 66);
    rebuiltHeaderEnvelope.set(encrypted, 66 + HEADER_NONCE.length);
    assert.deepEqual(rebuiltHeaderEnvelope, HEADER_ENVELOPE, "the browser's own header encryption matches the Desktop oracle byte for byte");

    const chunkAad = createDocumentChunkAssociatedData(VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, CHUNK_PLAINTEXT.length);
    const chunkEncrypted = new Uint8Array(await crypto.subtle.encrypt(
        { name: "AES-GCM", iv: CHUNK_NONCE, additionalData: chunkAad, tagLength: 128 }, contentKey, CHUNK_PLAINTEXT));
    const rebuiltChunkEnvelope = new Uint8Array(66 + CHUNK_NONCE.length + chunkEncrypted.length);
    rebuiltChunkEnvelope.set(chunkAad.subarray(0, 66), 0);
    rebuiltChunkEnvelope.set(CHUNK_NONCE, 66);
    rebuiltChunkEnvelope.set(chunkEncrypted, 66 + CHUNK_NONCE.length);
    assert.deepEqual(rebuiltChunkEnvelope, CHUNK_ENVELOPE, "the browser's own chunk encryption matches the Desktop oracle byte for byte");

    // ---- the production encrypt/decrypt functions round-trip with their own random nonce ----
    const roundTripHeader = await encryptDocumentHeaderWithCryptoKey(vaultKeyForDecrypt, VAULT_ID, DOCUMENT_ID, CONTENT_ID, header);
    assert.notDeepEqual(roundTripHeader, HEADER_ENVELOPE, "a fresh encryption never reuses the frozen nonce");
    decoded = await decryptDocumentHeaderWithCryptoKey(vaultKeyForDecrypt, VAULT_ID, DOCUMENT_ID, CONTENT_ID, roundTripHeader);
    assert.deepEqual(decoded.plaintextSha256, header.plaintextSha256);

    const roundTripChunk = await encryptDocumentChunkWithCryptoKey(contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, CHUNK_PLAINTEXT);
    const roundTripChunkPlaintext = await decryptDocumentChunkWithCryptoKey(contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, roundTripChunk);
    assert.deepEqual(roundTripChunkPlaintext, CHUNK_PLAINTEXT);

    // ---- every identity the AAD binds actually matters ----
    await assert.rejects(() => decryptDocumentHeaderWithCryptoKey(vaultKeyForDecrypt, DOCUMENT_ID, DOCUMENT_ID, CONTENT_ID, HEADER_ENVELOPE), "a wrong vaultId is rejected");
    await assert.rejects(() => decryptDocumentHeaderWithCryptoKey(vaultKeyForDecrypt, VAULT_ID, CONTENT_ID, CONTENT_ID, HEADER_ENVELOPE), "a wrong documentId is rejected");
    await assert.rejects(() => decryptDocumentHeaderWithCryptoKey(vaultKeyForDecrypt, VAULT_ID, DOCUMENT_ID, DOCUMENT_ID, HEADER_ENVELOPE), "a wrong contentId is rejected");
    await assert.rejects(() => decryptDocumentChunkWithCryptoKey(contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 1, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, CHUNK_ENVELOPE), "a wrong chunk index is rejected");
    await assert.rejects(() => decryptDocumentChunkWithCryptoKey(contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, 2, TOTAL_PLAINTEXT_BYTES, CHUNK_ENVELOPE), "a wrong total chunk count is rejected");
    await assert.rejects(() => decryptDocumentChunkWithCryptoKey(contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES + 1, CHUNK_ENVELOPE), "a wrong declared total size is rejected");
    await assert.rejects(() => decryptDocumentHeaderWithCryptoKey(vaultKeyForDecrypt, VAULT_ID, DOCUMENT_ID, CONTENT_ID, CHUNK_ENVELOPE), "a chunk envelope is not accepted as a header");
    await assert.rejects(() => decryptDocumentChunkWithCryptoKey(contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, HEADER_ENVELOPE), "a header envelope is not accepted as a chunk");

    const tampered = CHUNK_ENVELOPE.slice();
    tampered[tampered.length - 1] ^= 1;
    await assert.rejects(() => decryptDocumentChunkWithCryptoKey(contentKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, tampered), "a tampered tag is rejected");

    // ---- a content key derived with a different salt never opens this content ----
    const wrongSalt = CONTENT_KEY_SALT.slice();
    wrongSalt[0] ^= 1;
    const wrongKey = await deriveDocumentContentKey(derivation, VAULT_ID, DOCUMENT_ID, CONTENT_ID, wrongSalt);
    await assert.rejects(() => decryptDocumentChunkWithCryptoKey(wrongKey, VAULT_ID, DOCUMENT_ID, CONTENT_ID, 0, TOTAL_CHUNKS, TOTAL_PLAINTEXT_BYTES, CHUNK_ENVELOPE));

    // ---- a header round-trips through serialize/deserialize on its own, without any crypto ----
    const plain = deserializeDocumentHeaderPayload(serializeDocumentHeaderPayload(header));
    assert.deepEqual(plain, header);
} finally {
    for (const bytes of [plaintext, aad, encrypted]) { if (bytes instanceof Uint8Array) bytes.fill(0); }
}

const source = await readFile(new URL("../../src/PocketVault.BrowserCore/src/records/document-encryption.js", import.meta.url), "utf8");
for (const forbidden of ["Math.random", "fetch(", "localStorage", "sessionStorage", "indexedDB", "console."]) {
    assert.equal(source.includes(forbidden), false, `document-encryption.js must never use ${forbidden}`);
}

assert.equal(EnvelopePurpose.VaultDocumentHeader, 10);
assert.equal(EnvelopePurpose.VaultDocumentChunk, 11);

console.log("Document encryption interoperability tests passed.");
