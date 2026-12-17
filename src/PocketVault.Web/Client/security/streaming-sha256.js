// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// SHA-256 over a sequence of chunks, none of which need to be in memory at the same time.
//
// The WebCrypto SubtleCrypto API only digests a buffer that already exists whole; a document up to
// 250 MB is read and encrypted one 1 MiB block at a time (ADR-0036, F7; PvDocFormat.cs mirrors the
// same shape on the Desktop, with .NET's IncrementalHash), so nothing here can wait for the whole
// file. This is not a hand-written hash: SHA-256 itself comes from @noble/hashes, an audited,
// dependency-free, pure-JavaScript implementation (see docs/dependencies.md) — this module only
// gives it the shape the rest of the codebase expects.
import { sha256 } from "@noble/hashes/sha2.js";

/// A fresh digest in progress. update() may be called any number of times, in order, with the
/// plaintext bytes of each chunk as they are read; digest() may be called once, at the end, and
/// returns the 32-byte SHA-256 of everything update() was given, in the order it was given. Calling
/// either one again afterwards is a caller error, not a case this wraps: @noble/hashes already
/// rejects it ("hash was destroyed"), so there is nothing useful to add on top.
export function createStreamingSha256() {
    const hash = sha256.create();
    return {
        update(chunk) { hash.update(chunk); },
        digest() { return hash.digest(); }
    };
}

/// The same digest, for a buffer that is already whole — a convenience for tests and for anything
/// small enough not to need streaming at all.
export function sha256Of(bytes) {
    return sha256(bytes);
}
