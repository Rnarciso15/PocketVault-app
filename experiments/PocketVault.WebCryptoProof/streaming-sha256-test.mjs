// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { createStreamingSha256, sha256Of } from "../../src/PocketVault.Web/Client/security/streaming-sha256.js";

const hex = bytes => Buffer.from(bytes).toString("hex");
const ascii = text => new TextEncoder().encode(text);

// Two of the published NIST vectors for SHA-256: the empty message, and one built from a million
// repeats of "a" — the classic vector for exercising more than one internal block.
{
    const digest = createStreamingSha256();
    assert.equal(hex(digest.digest()), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
}
{
    const digest = createStreamingSha256();
    digest.update(ascii("abc"));
    assert.equal(hex(digest.digest()), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
}
{
    const million = new Uint8Array(1_000_000).fill(ascii("a")[0]);
    const digest = createStreamingSha256();
    // Fed in uneven pieces, not one call: the point of a streaming digest is that it does not care.
    for (let offset = 0; offset < million.length; offset += 65_537) {
        digest.update(million.subarray(offset, Math.min(offset + 65_537, million.length)));
    }
    assert.equal(hex(digest.digest()), "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0");
}

// The frozen oracle vector this ADR's own document tests use on the .NET side (PvDocFormatTests'
// Content(bytes): byte[i] = (i * 31 + 7) mod 256), 2.5 MiB — not a whole number of 1 MiB blocks —
// so that chunking at the real block size this format uses leaves a short last block. Both runtimes
// hash the exact same plaintext; both must reach the exact same digest, or a document round-tripped
// between them would carry a header the other side calls corrupt.
const FROZEN_SIZE = Math.floor(2.5 * 1024 * 1024);
const FROZEN_SHA256 = "a1a81b0201e686d9d62a38c2121217a3d25fe66bf3747a8df8b6de1b1c1ac91b";
function frozenContent() {
    const bytes = new Uint8Array(FROZEN_SIZE);
    for (let index = 0; index < FROZEN_SIZE; index += 1) bytes[index] = (index * 31 + 7) & 0xff;
    return bytes;
}

{
    // One shot, for a sanity check independent of chunking.
    assert.equal(hex(sha256Of(frozenContent())), FROZEN_SHA256);
}
{
    // The real block size (1 MiB, DocumentPolicy.ChunkSize on the Desktop): two full blocks and one
    // short one, the same split PvDocFormat.WriteAsync feeds its own IncrementalHash.
    const bytes = frozenContent();
    const chunkSize = 1024 * 1024;
    const digest = createStreamingSha256();
    for (let offset = 0; offset < bytes.length; offset += chunkSize) {
        digest.update(bytes.subarray(offset, Math.min(offset + chunkSize, bytes.length)));
    }
    assert.equal(hex(digest.digest()), FROZEN_SHA256, "chunked at the real block size matches the frozen oracle vector");
}
{
    // A digest is a pure function of the bytes, never of how they were split: an arbitrary, much
    // smaller chunking of the exact same content reaches the exact same result.
    const bytes = frozenContent();
    const digest = createStreamingSha256();
    for (let offset = 0; offset < bytes.length; offset += 777) {
        digest.update(bytes.subarray(offset, Math.min(offset + 777, bytes.length)));
    }
    assert.equal(hex(digest.digest()), FROZEN_SHA256, "chunk size does not change the digest");
}
{
    // Losing a chunk is not a no-op: proof the test above is actually exercising every byte, not
    // just the shape of the loop.
    const bytes = frozenContent();
    const digest = createStreamingSha256();
    const chunkSize = 1024 * 1024;
    let skippedOne = false;
    for (let offset = 0; offset < bytes.length; offset += chunkSize) {
        if (!skippedOne) { skippedOne = true; continue; }
        digest.update(bytes.subarray(offset, Math.min(offset + chunkSize, bytes.length)));
    }
    assert.notEqual(hex(digest.digest()), FROZEN_SHA256);
}
{
    // digest() is one-shot: calling it twice, or updating afterwards, throws rather than silently
    // returning nonsense — @noble/hashes' own guarantee, which this wrapper deliberately does not
    // duplicate. If a future @noble/hashes version stopped enforcing this, a document's committed
    // hash could quietly be computed from a digest that kept accepting bytes past what the caller
    // believed was final; this is what would catch that.
    const digest = createStreamingSha256();
    digest.update(ascii("abc"));
    digest.digest();
    assert.throws(() => digest.digest());
    assert.throws(() => digest.update(ascii("more")));
}

console.log("Streaming SHA-256 tests passed.");
