// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createStreamingSha256 } from "./streaming-sha256.js";

// Reading a document's content back: the header first (it carries the content key's
// salt and the plaintext's own SHA-256), then one block at a time, decrypted and checked against that
// hash only once every block is in — a truncated or reordered download is caught here, not silently
// handed to the caller as a valid file. Resuming a download interrupted by a reload is not here yet,
// the same as the upload side; this is one browser session, start to finish.
export class DocumentDownloadCancelledError extends Error {
    constructor() {
        super("The document download was cancelled.");
        this.name = "DocumentDownloadCancelledError";
    }
}

export class DocumentIntegrityError extends Error {
    constructor() {
        super("The downloaded document does not match its declared hash.");
        this.name = "DocumentIntegrityError";
    }
}

function sameBytes(left, right) {
    if (left.length !== right.length) { return false; }
    let difference = 0;
    for (let index = 0; index < left.length; index++) { difference |= left[index] ^ right[index]; }
    return difference === 0;
}

/// `documentId` and `contentId` are the caller's, read from wherever the metadata record already put
/// them; this module has no way to discover either on its own. Returns a `Blob` of the plaintext.
/// `onProgress`, if given, is called after every block with `{ downloadedBytes, totalBytes,
/// chunkIndex, totalChunks }`. `signal`, if given, is an `AbortSignal`; cancelling rejects with
/// `DocumentDownloadCancelledError`.
export async function downloadDocument({ vaultId, documentId, contentId, session, transport, signal, onProgress, mimeType }) {
    const throwIfCancelled = () => {
        if (signal?.aborted) { throw new DocumentDownloadCancelledError(); }
    };

    throwIfCancelled();
    const metadata = await transport.getMetadata(vaultId, contentId);
    if (metadata.state !== "committed" || metadata.header === null) {
        throw new Error("This document is not ready to download.");
    }
    const header = await session.decryptDocumentHeader(documentId, contentId, metadata.header);
    if (header.totalChunks !== metadata.totalChunks || header.totalPlaintextBytes !== metadata.totalContentBytes) {
        throw new Error("The document's header does not match its own metadata.");
    }

    const digest = createStreamingSha256();
    const parts = [];
    let downloadedBytes = 0;

    for (let index = 0; index < header.totalChunks; index++) {
        throwIfCancelled();
        const envelope = await transport.getChunk(vaultId, contentId, index);
        throwIfCancelled();
        const plaintext = await session.decryptDocumentChunk(
            documentId, contentId, header.contentKeySalt, index, header.totalChunks, header.totalPlaintextBytes, envelope);
        digest.update(plaintext);
        parts.push(plaintext);
        downloadedBytes += plaintext.length;
        onProgress?.({ downloadedBytes, totalBytes: header.totalPlaintextBytes, chunkIndex: index, totalChunks: header.totalChunks });
    }

    if (downloadedBytes !== header.totalPlaintextBytes || !sameBytes(digest.digest(), header.plaintextSha256)) {
        throw new DocumentIntegrityError();
    }
    return new Blob(parts, mimeType ? { type: mimeType } : undefined);
}
