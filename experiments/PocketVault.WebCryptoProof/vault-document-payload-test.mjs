// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { decodeVaultDocumentPayload } from "../../src/PocketVault.BrowserCore/src/records/vault-document-payload.js";

const encoder = new TextEncoder();
const DOCUMENT_ID = Uint8Array.from([0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff, 0x00]);
const SHA256_HEX = "000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F";

function payload(overrides = {}) {
    return {
        documentId: "11223344-5566-7788-99aa-bbccddeeff00",
        contentId: "22334455-6677-8899-aabb-ccddeeff0011",
        fileName: "Synthetic.pdf",
        description: null,
        mediaType: "application/pdf",
        sizeBytes: 2_500_000,
        contentSha256: SHA256_HEX,
        totalChunks: 3,
        createdUtc: 1700000000000,
        updatedUtc: 1700000001000,
        linkedEntryIds: ["33445566-7788-99aa-bbcc-ddeeff001122"],
        ciphertextBytes: 3_146_010,
        pad: " ".repeat(16),
        ...overrides
    };
}

function decode(value, id = DOCUMENT_ID) {
    return decodeVaultDocumentPayload(encoder.encode(JSON.stringify(value)), id);
}

const valid = decode(payload());
assert.equal(valid.fileName, "Synthetic.pdf");
assert.equal(valid.description, null);
assert.equal(valid.mediaType, "application/pdf");
assert.equal(valid.sizeBytes, 2_500_000);
assert.equal(valid.totalChunks, 3);
assert.deepEqual([...valid.linkedEntryIds], ["33445566-7788-99aa-bbcc-ddeeff001122"]);
assert.equal(valid.ciphertextBytes, 3_146_010);
assert.equal(valid.contentSha256 instanceof Uint8Array, true);
assert.equal(valid.contentSha256.length, 32);
assert.equal(valid.contentSha256[0], 0x00);
assert.equal(valid.contentSha256[31], 0x1f);
assert.equal("revision" in valid, false);
assert.equal("pad" in valid, false);

const noDescription = decode(payload());
assert.equal(noDescription.description, null);
const withDescription = decode(payload({ description: "café €" }));
assert.equal(withDescription.description, "café €");

const noLinks = decode(payload({ linkedEntryIds: [] }));
assert.deepEqual([...noLinks.linkedEntryIds], []);

for (const [name, action] of [
    ["unexpected property", () => decode(payload({ revision: 1 }))],
    ["wrong documentId", () => decode(payload({ documentId: "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee" }))],
    ["bad contentId", () => decode(payload({ contentId: "not-a-guid" }))],
    ["empty fileName", () => decode(payload({ fileName: "" }))],
    ["fileName limit", () => decode(payload({ fileName: "x".repeat(261) }))],
    ["fileName with path separator", () => decode(payload({ fileName: "a/b.pdf" }))],
    ["fileName with backslash", () => decode(payload({ fileName: "a\\b.pdf" }))],
    ["fileName with colon", () => decode(payload({ fileName: "a:b.pdf" }))],
    ["description limit", () => decode(payload({ description: "x".repeat(4097) }))],
    ["empty mediaType", () => decode(payload({ mediaType: "" }))],
    ["mediaType limit", () => decode(payload({ mediaType: "x".repeat(256) }))],
    ["negative sizeBytes", () => decode(payload({ sizeBytes: -1 }))],
    ["oversized sizeBytes", () => decode(payload({ sizeBytes: 250 * 1024 * 1024 + 1 }))],
    ["bad sha256 hex", () => decode(payload({ contentSha256: "zz" }))],
    ["short sha256", () => decode(payload({ contentSha256: SHA256_HEX.slice(0, 62) }))],
    ["totalChunks mismatch", () => decode(payload({ totalChunks: 4 }))],
    ["too many links", () => decode(payload({ linkedEntryIds: Array.from({ length: 257 }, (_, i) => DOCUMENT_ID_LIKE(i)) }))],
    ["duplicate links", () => decode(payload({ linkedEntryIds: ["33445566-7788-99aa-bbcc-ddeeff001122", "33445566-7788-99aa-bbcc-ddeeff001122"] }))],
    ["invalid link guid", () => decode(payload({ linkedEntryIds: ["not-a-guid"] }))],
    ["negative ciphertextBytes", () => decode(payload({ ciphertextBytes: -1 }))],
    ["bad date", () => decode(payload({ createdUtc: 1.5 }))],
    ["bad padding", () => decode(payload({ pad: 1 }))],
    ["missing padding", () => { const value = payload(); delete value.pad; decode(value); }],
    ["invalid utf8", () => decodeVaultDocumentPayload(Uint8Array.of(0xc3, 0x28), DOCUMENT_ID)]
]) {
    assert.throws(action, name);
}

function DOCUMENT_ID_LIKE(index) {
    const hex = index.toString(16).padStart(8, "0");
    return `${hex}-0000-0000-0000-000000000000`;
}

DOCUMENT_ID.fill(0);
console.log("VaultDocument payload tests passed.");
