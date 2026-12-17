// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createStreamingSha256 } from "./streaming-sha256.js";

// Encrypting and uploading a document's content: begin, seal and send one 1 MiB block
// at a time, then seal and commit the header once every block has landed. What "the document" is —
// its name, its folder, which entry it belongs to — is the metadata record's job, not this module's;
// this only ever produces a contentId and a header for the caller to reference from there. Resuming
// an upload interrupted by a reload is not here yet:
// this is one browser session, start to finish, that can only be cancelled, not paused and reopened.
const CHUNK_SIZE = 1024 * 1024;
const IDENTIFIER_SIZE = 16;
const SALT_SIZE = 32;
const MINIMUM_BYTES = 1;
const MAXIMUM_BYTES = 250_000_000;

export class DocumentUploadCancelledError extends Error {
    constructor() {
        super("The document upload was cancelled.");
        this.name = "DocumentUploadCancelledError";
    }
}

function chunkCountFor(totalBytes) {
    return Math.ceil(totalBytes / CHUNK_SIZE);
}

/// `documentId` is the caller's: the logical document this content becomes a version of. `file` is
/// any `Blob` (a real `File` from an `<input>`, or one built for a test). `onProgress`, if given, is
/// called after every block with `{ uploadedBytes, totalBytes, chunkIndex, totalChunks }`. `signal`,
/// if given, is an `AbortSignal`; cancelling in the middle asks the server to give up on the content
/// too (best effort — a slow or failed abort never hides the cancellation itself) and rejects with
/// `DocumentUploadCancelledError`. On success, returns `{ contentId, totalChunks, totalContentBytes,
/// plaintextSha256 }`: the salt is inside the sealed header the server already has, so nothing here
/// need be kept by the caller except what it already had (documentId, and now this contentId).
export async function uploadDocument({ vaultId, documentId, file, session, transport, signal, onProgress }) {
    if (!(file instanceof Blob)) {
        throw new TypeError("A document upload needs a File or Blob.");
    }
    const totalContentBytes = file.size;
    if (!Number.isInteger(totalContentBytes) || totalContentBytes < MINIMUM_BYTES || totalContentBytes > MAXIMUM_BYTES) {
        throw new RangeError("The document's size is out of range.");
    }

    const totalChunks = chunkCountFor(totalContentBytes);
    const contentId = crypto.getRandomValues(new Uint8Array(IDENTIFIER_SIZE));
    const salt = crypto.getRandomValues(new Uint8Array(SALT_SIZE));
    const digest = createStreamingSha256();

    const throwIfCancelled = () => {
        if (signal?.aborted) { throw new DocumentUploadCancelledError(); }
    };

    try {
        throwIfCancelled();
        await transport.begin(vaultId, contentId, totalChunks, totalContentBytes);

        for (let index = 0; index < totalChunks; index++) {
            throwIfCancelled();
            const start = index * CHUNK_SIZE;
            const end = Math.min(start + CHUNK_SIZE, totalContentBytes);
            const plaintext = new Uint8Array(await file.slice(start, end).arrayBuffer());
            digest.update(plaintext);
            const envelope = await session.encryptDocumentChunk(
                documentId, contentId, salt, index, totalChunks, totalContentBytes, plaintext);
            throwIfCancelled();
            await transport.putChunk(vaultId, contentId, index, envelope);
            onProgress?.({ uploadedBytes: end, totalBytes: totalContentBytes, chunkIndex: index, totalChunks });
        }

        throwIfCancelled();
        const plaintextSha256 = digest.digest();
        const header = {
            documentId, contentId, totalChunks, chunkSize: CHUNK_SIZE,
            totalPlaintextBytes: totalContentBytes, plaintextSha256, contentKeySalt: salt
        };
        const headerEnvelope = await session.encryptDocumentHeader(documentId, contentId, header);
        await transport.commit(vaultId, contentId, headerEnvelope);
        return Object.freeze({ contentId, totalChunks, totalContentBytes, plaintextSha256 });
    } catch (error) {
        if (error instanceof DocumentUploadCancelledError) {
            try { await transport.abort(vaultId, contentId); } catch { /* best effort: nothing left to clean up if this also fails */ }
        }
        throw error;
    }
}
