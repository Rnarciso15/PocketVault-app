// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { downloadDocument, DocumentDownloadCancelledError, DocumentIntegrityError } from "../../src/PocketVault.Web/Client/security/document-download.js";

const VAULT = new Uint8Array(16).fill(1);
const DOCUMENT = new Uint8Array(16).fill(2);
const CONTENT = new Uint8Array(16).fill(3);
const SALT = new Uint8Array(32).fill(4);

function envelopeFor(index, plaintext) {
    const tagged = new Uint8Array(plaintext.length + 2);
    tagged.set([0xee, index]);
    tagged.set(plaintext, 2);
    return tagged;
}

function fakeTransport({ state = "committed", header, chunks }) {
    const calls = { getMetadata: [], getChunk: [] };
    return {
        calls,
        async getMetadata(vaultId, contentId) {
            calls.getMetadata.push({ vaultId, contentId });
            return Object.freeze({ state, totalChunks: chunks.length, totalContentBytes: chunks.reduce((sum, c) => sum + c.length, 0), header });
        },
        async getChunk(vaultId, contentId, index) {
            calls.getChunk.push({ vaultId, contentId, index });
            return envelopeFor(index, chunks[index]);
        }
    };
}

function fakeSession(headerPayload) {
    return {
        async decryptDocumentHeader() { return headerPayload; },
        async decryptDocumentChunk(documentId, contentId, salt, chunkIndex, totalChunks, totalPlaintextBytes, envelope) {
            // The inverse of envelopeFor: strip the two-byte tag this test file's fake sealing added.
            return envelope.subarray(2);
        }
    };
}

async function blobText(blob) {
    return new TextDecoder().decode(await blob.arrayBuffer());
}

// ---- a small, single-chunk document ------------------------------------------------------------

{
    const content = new TextEncoder().encode("PocketVault synthetic document content");
    const header = Object.freeze({
        documentId: DOCUMENT, contentId: CONTENT, totalChunks: 1, chunkSize: 1024 * 1024,
        totalPlaintextBytes: content.length, plaintextSha256: Uint8Array.from(createHash("sha256").update(content).digest()),
        contentKeySalt: SALT
    });
    const transport = fakeTransport({ header: Uint8Array.of(1, 2, 3), chunks: [content] });
    const session = fakeSession(header);
    const progress = [];

    const blob = await downloadDocument({
        vaultId: VAULT, documentId: DOCUMENT, contentId: CONTENT, session, transport, onProgress: entry => progress.push(entry)
    });

    assert.equal(await blobText(blob), "PocketVault synthetic document content");
    assert.equal(transport.calls.getChunk.length, 1);
    assert.deepEqual(progress, [{ downloadedBytes: content.length, totalBytes: content.length, chunkIndex: 0, totalChunks: 1 }]);
}

// ---- a document spanning two blocks -------------------------------------------------------------

{
    const chunkSize = 1024 * 1024;
    const first = new Uint8Array(chunkSize);
    for (let index = 0; index < first.length; index++) { first[index] = index % 256; }
    const second = new Uint8Array(100).fill(9);
    const whole = new Uint8Array(chunkSize + 100);
    whole.set(first, 0);
    whole.set(second, chunkSize);
    const header = Object.freeze({
        documentId: DOCUMENT, contentId: CONTENT, totalChunks: 2, chunkSize,
        totalPlaintextBytes: whole.length, plaintextSha256: Uint8Array.from(createHash("sha256").update(whole).digest()),
        contentKeySalt: SALT
    });
    const transport = fakeTransport({ header: Uint8Array.of(1), chunks: [first, second] });
    const session = fakeSession(header);

    const blob = await downloadDocument({ vaultId: VAULT, documentId: DOCUMENT, contentId: CONTENT, session, transport });
    assert.equal(blob.size, whole.length);
    assert.deepEqual(new Uint8Array(await blob.arrayBuffer()), whole);
}

// ---- not ready yet ------------------------------------------------------------------------------

{
    const transport = fakeTransport({ state: "uploading", header: null, chunks: [] });
    const session = fakeSession({});
    await assert.rejects(() => downloadDocument({ vaultId: VAULT, documentId: DOCUMENT, contentId: CONTENT, session, transport }));
}

// ---- the header's own totals must agree with what the store separately tracked -------------------

{
    // The block count the header declares (and will fetch that many of) disagrees with what the
    // store separately tracked — checked before ever fetching a block, not left to coincidentally
    // surface as a hash mismatch at the end.
    const first = new TextEncoder().encode("x");
    const second = new TextEncoder().encode("y");
    const whole = new TextEncoder().encode("xy");
    const header = Object.freeze({
        documentId: DOCUMENT, contentId: CONTENT, totalChunks: 2, chunkSize: 1024 * 1024,
        totalPlaintextBytes: whole.length, plaintextSha256: Uint8Array.from(createHash("sha256").update(whole).digest()), contentKeySalt: SALT
    });
    const transport = fakeTransport({ header: Uint8Array.of(1), chunks: [first, second] });
    transport.getMetadata = async () => Object.freeze({ state: "committed", totalChunks: 1, totalContentBytes: whole.length, header: Uint8Array.of(1) });
    const session = fakeSession(header);
    await assert.rejects(() => downloadDocument({ vaultId: VAULT, documentId: DOCUMENT, contentId: CONTENT, session, transport }));
    assert.equal(transport.calls.getChunk.length, 0, "the mismatch is caught before any block is fetched");
}

// ---- a mismatched hash is never handed back as a valid file ---------------------------------------

{
    const content = new TextEncoder().encode("PocketVault synthetic document content");
    const header = Object.freeze({
        documentId: DOCUMENT, contentId: CONTENT, totalChunks: 1, chunkSize: 1024 * 1024,
        totalPlaintextBytes: content.length, plaintextSha256: new Uint8Array(32), // wrong on purpose
        contentKeySalt: SALT
    });
    const transport = fakeTransport({ header: Uint8Array.of(1), chunks: [content] });
    const session = fakeSession(header);
    await assert.rejects(() => downloadDocument({ vaultId: VAULT, documentId: DOCUMENT, contentId: CONTENT, session, transport }), DocumentIntegrityError);
}

// ---- cancellation ---------------------------------------------------------------------------------

{
    const chunkSize = 1024 * 1024;
    const first = new Uint8Array(chunkSize);
    const second = new Uint8Array(100);
    const whole = new Uint8Array(chunkSize + 100);
    const header = Object.freeze({
        documentId: DOCUMENT, contentId: CONTENT, totalChunks: 2, chunkSize,
        totalPlaintextBytes: whole.length, plaintextSha256: Uint8Array.from(createHash("sha256").update(whole).digest()), contentKeySalt: SALT
    });
    const transport = fakeTransport({ header: Uint8Array.of(1), chunks: [first, second] });
    const session = fakeSession(header);
    const controller = new AbortController();
    transport.getChunk = async (vaultId, contentId, index) => {
        if (index === 1) { controller.abort(); }
        return envelopeFor(index, index === 0 ? first : second);
    };

    await assert.rejects(
        () => downloadDocument({ vaultId: VAULT, documentId: DOCUMENT, contentId: CONTENT, session, transport, signal: controller.signal }),
        DocumentDownloadCancelledError);
}

console.log("Document download tests passed.");
