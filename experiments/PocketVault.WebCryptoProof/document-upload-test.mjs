// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { uploadDocument, DocumentUploadCancelledError } from "../../src/PocketVault.Web/Client/security/document-upload.js";

const VAULT = new Uint8Array(16).fill(1);
const DOCUMENT = new Uint8Array(16).fill(2);

function fakeTransport() {
    const calls = { begin: [], putChunk: [], commit: [], abort: [] };
    const chunks = new Map();
    return {
        calls,
        chunks,
        async begin(vaultId, contentId, totalChunks, totalContentBytes) {
            calls.begin.push({ vaultId, contentId, totalChunks, totalContentBytes });
        },
        async putChunk(vaultId, contentId, index, envelope) {
            calls.putChunk.push({ vaultId, contentId, index, envelope });
            chunks.set(index, envelope);
        },
        async commit(vaultId, contentId, header) {
            calls.commit.push({ vaultId, contentId, header });
        },
        async abort(vaultId, contentId) {
            calls.abort.push({ vaultId, contentId });
        }
    };
}

// A fake session: "encrypts" a chunk by tagging it with its index so the test can tell blocks apart
// without needing real AES-GCM (that guarantee belongs to document-encryption.js and is proven there
// against the Desktop oracle; this file is only about the upload loop around it).
function fakeSession() {
    const encryptChunkCalls = [];
    const encryptHeaderCalls = [];
    return {
        encryptChunkCalls,
        encryptHeaderCalls,
        async encryptDocumentChunk(documentId, contentId, salt, chunkIndex, totalChunks, totalPlaintextBytes, plaintext) {
            encryptChunkCalls.push({ documentId, contentId, salt, chunkIndex, totalChunks, totalPlaintextBytes, plaintext: plaintext.slice() });
            const tagged = new Uint8Array(plaintext.length + 2);
            tagged.set([0xee, chunkIndex]);
            tagged.set(plaintext, 2);
            return tagged;
        },
        async encryptDocumentHeader(documentId, contentId, header) {
            encryptHeaderCalls.push({ documentId, contentId, header });
            return Uint8Array.of(0xff, ...header.plaintextSha256.subarray(0, 4));
        }
    };
}

// ---- a small, single-chunk file --------------------------------------------------------------------

{
    const content = new TextEncoder().encode("PocketVault synthetic document content");
    const file = new Blob([content]);
    const transport = fakeTransport();
    const session = fakeSession();

    const result = await uploadDocument({ vaultId: VAULT, documentId: DOCUMENT, file, session, transport });

    assert.equal(transport.calls.begin.length, 1);
    assert.equal(transport.calls.begin[0].totalChunks, 1);
    assert.equal(transport.calls.begin[0].totalContentBytes, content.length);
    assert.equal(transport.calls.putChunk.length, 1);
    assert.deepEqual(session.encryptChunkCalls[0].plaintext, content);
    assert.equal(session.encryptChunkCalls[0].chunkIndex, 0);
    assert.equal(session.encryptChunkCalls[0].totalChunks, 1);
    assert.equal(session.encryptChunkCalls[0].totalPlaintextBytes, content.length);
    assert.equal(session.encryptChunkCalls[0].salt.length, 32);
    assert.equal(transport.calls.commit.length, 1);
    assert.equal(result.totalChunks, 1);
    assert.equal(result.totalContentBytes, content.length);
    assert.deepEqual(result.plaintextSha256, Uint8Array.from(createHash("sha256").update(content).digest()));

    // The header's own declared hash is exactly the digest of the plaintext this loop actually saw.
    assert.deepEqual(session.encryptHeaderCalls[0].header.plaintextSha256, result.plaintextSha256);
    assert.equal(session.encryptHeaderCalls[0].header.totalPlaintextBytes, content.length);
    assert.equal(session.encryptHeaderCalls[0].header.chunkSize, 1024 * 1024);
    assert.deepEqual(session.encryptHeaderCalls[0].header.contentId, result.contentId);
}

// ---- a file spanning two blocks ---------------------------------------------------------------------

{
    const chunkSize = 1024 * 1024;
    const content = new Uint8Array(chunkSize + 100);
    for (let index = 0; index < content.length; index++) { content[index] = index % 256; }
    const file = new Blob([content]);
    const transport = fakeTransport();
    const session = fakeSession();
    const progress = [];

    const result = await uploadDocument({
        vaultId: VAULT, documentId: DOCUMENT, file, session, transport, onProgress: entry => progress.push(entry)
    });

    assert.equal(transport.calls.begin[0].totalChunks, 2);
    assert.equal(transport.calls.putChunk.length, 2);
    assert.equal(session.encryptChunkCalls[0].plaintext.length, chunkSize);
    assert.equal(session.encryptChunkCalls[1].plaintext.length, 100);
    assert.deepEqual(session.encryptChunkCalls[0].plaintext, content.subarray(0, chunkSize));
    assert.deepEqual(session.encryptChunkCalls[1].plaintext, content.subarray(chunkSize));
    assert.equal(result.totalChunks, 2);
    assert.deepEqual(result.plaintextSha256, Uint8Array.from(createHash("sha256").update(content).digest()));

    assert.deepEqual(progress, [
        { uploadedBytes: chunkSize, totalBytes: content.length, chunkIndex: 0, totalChunks: 2 },
        { uploadedBytes: content.length, totalBytes: content.length, chunkIndex: 1, totalChunks: 2 }
    ]);
}

// ---- validation ---------------------------------------------------------------------------------

{
    const transport = fakeTransport();
    const session = fakeSession();
    await assert.rejects(() => uploadDocument({ vaultId: VAULT, documentId: DOCUMENT, file: new Blob([]), session, transport }), RangeError);
    await assert.rejects(() => uploadDocument({ vaultId: VAULT, documentId: DOCUMENT, file: "not-a-blob", session, transport }), TypeError);
}

{
    class HugeBlob extends Blob {
        get size() { return 250_000_001; }
    }
    const transport = fakeTransport();
    const session = fakeSession();
    await assert.rejects(
        () => uploadDocument({ vaultId: VAULT, documentId: DOCUMENT, file: new HugeBlob([]), session, transport }), RangeError);
    assert.equal(transport.calls.begin.length, 0, "an oversized file never reaches the server at all");
}

// ---- cancellation ---------------------------------------------------------------------------------

{
    const content = new Uint8Array((1024 * 1024) + 100);
    const file = new Blob([content]);
    const transport = fakeTransport();
    const controller = new AbortController();
    const session = fakeSession();
    session.encryptDocumentChunk = async (documentId, contentId, salt, chunkIndex, ...rest) => {
        if (chunkIndex === 1) { controller.abort(); }
        return Uint8Array.of(0xee, chunkIndex);
    };

    await assert.rejects(
        () => uploadDocument({ vaultId: VAULT, documentId: DOCUMENT, file, session, transport, signal: controller.signal }),
        DocumentUploadCancelledError);
    assert.equal(transport.calls.commit.length, 0, "a cancelled upload never commits");
    assert.equal(transport.calls.abort.length, 1, "cancelling asks the server to give up on the content");
    assert.equal(transport.calls.abort[0].contentId, transport.calls.begin[0].contentId);
}

{
    // Cancelling before the upload ever starts still tries to clean up (harmlessly, if begin() never ran).
    const transport = fakeTransport();
    const session = fakeSession();
    const controller = new AbortController();
    controller.abort();
    await assert.rejects(
        () => uploadDocument({ vaultId: VAULT, documentId: DOCUMENT, file: new Blob([new Uint8Array(10)]), session, transport, signal: controller.signal }),
        DocumentUploadCancelledError);
    assert.equal(transport.calls.begin.length, 0);
}

console.log("Document upload tests passed.");
