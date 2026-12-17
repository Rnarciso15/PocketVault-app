// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createVaultDocumentAssociatedData, serializeVaultDocumentPayload } from "../../src/PocketVault.BrowserCore/src/records/vault-document-encryption.js";
import { prepareVaultDocumentForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-document-context.js";
import { decryptVaultEntryWithCryptoKey } from "../../src/PocketVault.BrowserCore/src/records/vault-entry.js";
import { decodeVaultDocumentPayload } from "../../src/PocketVault.BrowserCore/src/records/vault-document-payload.js";

const hex = value => Uint8Array.from(value.match(/.{2}/g).map(byte => Number.parseInt(byte, 16)));
const base64 = value => new Uint8Array(Buffer.from(value, "base64"));

// Same frozen vector as WebDocumentMetadataCryptoInteroperabilityTests.cs: a synthetic
// DocumentMetadata record, encrypted by the real Desktop primitives (VaultDocumentPayloadCodec +
// CryptoEnvelopeCodec + AesGcm), captured once and hardcoded on both sides. Neither side calls the
// other; what ties them together is this shared, independently-reproduced vector.
const VEK = hex("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
const NONCE = hex("707172737475767778797A7B");
const DOCUMENT_ID = hex("D1E2F3A4B5C67D8E9FA0B1C2D3E4F5A6");
const HEADER = { vaultId: hex("00112233445566778899AABBCCDDEEFF"), vaultKeyId: hex("102132435465768798A9BACBDCEDFE0F") };
const EXPECTED_AAD = hex("50564C54020C0100102132435465768798A9BACBDCEDFE0F00000001D1E2F3A4B5C67D8E9FA0B1C2D3E4F5A60C100000080000112233445566778899AABBCCDDEEFF");

const EXPECTED_CIPHERTEXT_AND_TAG = base64(
    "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"
);

const SHA256 = Uint8Array.from({ length: 32 }, (_, index) => index);

const DOCUMENT = Object.freeze({
    documentId: "d1e2f3a4-b5c6-7d8e-9fa0-b1c2d3e4f5a6",
    contentId: "c1d2e3f4-a5b6-c7d8-e9fa-0b1c2d3e4f5a",
    fileName: "Contrato <arrendamento> & notas.pdf",
    description: "PocketVault browser interoperability fixture — café €",
    mediaType: "application/pdf",
    sizeBytes: 2_500_000,
    contentSha256: SHA256,
    totalChunks: 3,
    createdUtc: 1700000000000,
    updatedUtc: 1700003600000,
    linkedEntryIds: ["11223344-5566-7788-99aa-bbccddeeff00", "22334455-6677-8899-aabb-ccddeeff0011"],
    ciphertextBytes: 3_146_010
});

function compose(aad, nonce, ciphertextAndTag) {
    const result = new Uint8Array(aad.length + nonce.length + ciphertextAndTag.length);
    result.set(aad);
    result.set(nonce, aad.length);
    result.set(ciphertextAndTag, aad.length + nonce.length);
    return result;
}

let plaintext; let aad; let encrypted; let pvlt; let decrypted;
try {
    plaintext = serializeVaultDocumentPayload(DOCUMENT_ID, DOCUMENT);
    assert.equal(plaintext.length, 2048, "the payload lands on a Desktop padding bucket");
    const json = new TextDecoder().decode(plaintext);
    assert.equal(json.includes("\\u003C"), true, "HTML-sensitive ASCII uses the System.Text.Json escape");
    assert.equal(json.includes("\\u2014"), true, "the em dash (non-ASCII) uses the System.Text.Json escape");
    assert.equal(json.startsWith("{\"documentId\":"), true, "property order follows the Desktop payload record");
    assert.equal(json.indexOf("\"ciphertextBytes\"") > json.indexOf("\"linkedEntryIds\""), true);

    aad = createVaultDocumentAssociatedData(HEADER, DOCUMENT_ID, plaintext.length);
    assert.deepEqual(aad, EXPECTED_AAD);
    assert.equal(aad[5], 12, "the authenticated purpose is VaultDocumentMetadata, never VaultEntry or VaultNote");

    const key = await crypto.subtle.importKey("raw", VEK, { name: "AES-GCM" }, false, ["encrypt"]);
    encrypted = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: NONCE, additionalData: aad, tagLength: 128 }, key, plaintext));
    pvlt = compose(aad, NONCE, encrypted);
    assert.equal(Buffer.from(encrypted).equals(EXPECTED_CIPHERTEXT_AND_TAG), true, "the browser reproduces the frozen Desktop ciphertext and tag byte for byte");

    decrypted = await decryptVaultEntryWithCryptoKey(
        await crypto.subtle.importKey("raw", VEK, { name: "AES-GCM" }, false, ["decrypt"]),
        prepareVaultDocumentForDecrypt(HEADER, DOCUMENT_ID, pvlt).envelope);
    const decoded = decodeVaultDocumentPayload(decrypted, DOCUMENT_ID);
    assert.equal(decoded.fileName, DOCUMENT.fileName);
    assert.equal(decoded.description, DOCUMENT.description);
    assert.equal(decoded.mediaType, DOCUMENT.mediaType);
    assert.equal(decoded.sizeBytes, DOCUMENT.sizeBytes);
    assert.equal(decoded.totalChunks, DOCUMENT.totalChunks);
    assert.deepEqual([...decoded.linkedEntryIds], DOCUMENT.linkedEntryIds);
    assert.equal(decoded.ciphertextBytes, DOCUMENT.ciphertextBytes);
    assert.deepEqual(decoded.contentSha256, SHA256);
    assert.equal("pad" in decoded, false);

    const sparse = Object.freeze({ ...DOCUMENT, fileName: "a.txt", description: null, sizeBytes: 0, totalChunks: 0, contentSha256: SHA256, linkedEntryIds: [], ciphertextBytes: 0 });
    assert.equal(serializeVaultDocumentPayload(DOCUMENT_ID, sparse).length, 2048, "a sparse document still pads to the smallest Desktop bucket");
    const manyLinks = Object.freeze({ ...sparse, linkedEntryIds: Array.from({ length: 200 }, (_, i) => `11223344-5566-7788-99aa-${(i).toString(16).padStart(12, "0")}`) });
    assert.equal(serializeVaultDocumentPayload(DOCUMENT_ID, manyLinks).length >= 8192, true, "many links push past the smaller buckets");

    for (const action of [
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, revision: 1 }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, documentId: "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee" }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, fileName: "" }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, fileName: "a/b.pdf" }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, fileName: "x".repeat(261) }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, mediaType: "" }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, description: "x".repeat(4097) }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, sizeBytes: -1 }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, sizeBytes: 250 * 1024 * 1024 + 1 }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, contentSha256: new Uint8Array(31) }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, totalChunks: DOCUMENT.totalChunks + 1 }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, linkedEntryIds: ["not-a-guid"] }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, linkedEntryIds: [DOCUMENT.linkedEntryIds[0], DOCUMENT.linkedEntryIds[0]] }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, linkedEntryIds: Array.from({ length: 257 }, () => DOCUMENT.linkedEntryIds[0]) }),
        () => serializeVaultDocumentPayload(DOCUMENT_ID, { ...DOCUMENT, ciphertextBytes: -1 }),
        () => serializeVaultDocumentPayload(new Uint8Array(16), DOCUMENT)
    ]) {
        assert.throws(action);
    }
} finally {
    for (const bytes of [plaintext, aad, encrypted, pvlt, decrypted, VEK, NONCE, DOCUMENT_ID, HEADER.vaultId, HEADER.vaultKeyId, EXPECTED_AAD, SHA256]) {
        bytes?.fill?.(0);
    }
}

const source = await readFile(new URL("../../src/PocketVault.BrowserCore/src/records/vault-document-encryption.js", import.meta.url), "utf8");
for (const forbidden of ["Math.random", "fetch(", "localStorage", "sessionStorage", "indexedDB", "console."]) {
    assert.equal(source.includes(forbidden), false, `the document metadata encoder must not contain ${forbidden}`);
}

console.log("Browser-to-Desktop VaultDocumentMetadata encryption interoperability vector passed.");
