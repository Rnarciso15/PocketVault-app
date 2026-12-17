// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import {
    createDocumentContentClient, DocumentContentConflictError, DocumentContentSessionError, DocumentContentTransportError
} from "../../src/PocketVault.Web/Client/security/document-content-transport.js";

const VAULT = Uint8Array.from({ length: 16 }, (_, index) => index + 1);
const VAULT_GUID = "01020304-0506-0708-090a-0b0c0d0e0f10";
const CONTENT = Uint8Array.from({ length: 16 }, (_, index) => 0xf0 - index);
const CONTENT_GUID = "f0efeeed-eceb-eae9-e8e7-e6e5e4e3e2e1";
const CONTENT_URL = `/api/vaults/${VAULT_GUID}/documents/${CONTENT_GUID}`;

function transport(handler) {
    const calls = [];
    const client = createDocumentContentClient({
        fetch: async (path, init) => {
            calls.push({ path, method: init.method, body: init.body ?? null, headers: init.headers ?? {} });
            if (path === "/api/auth/antiforgery") {
                return { ok: true, status: 200, async json() { return { requestToken: "synthetic-antiforgery-token" }; } };
            }
            return handler(path, init);
        }
    });
    return { calls, client };
}

const ok = body => ({ ok: true, status: 200, async json() { return body; }, async arrayBuffer() { return body; } });
const status = value => ({ ok: false, status: value, async json() { throw new Error("no body"); } });
const toBase64Url = bytes => Buffer.from(bytes).toString("base64url");

// ---- begin --------------------------------------------------------------------------------------

{
    const { calls, client } = transport(() => ok(null));
    await client.begin(VAULT, CONTENT, 3, 2_500_000);
    const [, call] = calls;
    assert.equal(call.path, CONTENT_URL);
    assert.equal(call.method, "POST");
    assert.equal(call.headers["RequestVerificationToken"], "synthetic-antiforgery-token");
    assert.equal(typeof call.headers["Idempotency-Key"], "string");
    assert.deepEqual(JSON.parse(call.body), { totalChunks: 3, totalContentBytes: 2_500_000 });
}

{
    const { client } = transport(() => ok(null));
    await assert.rejects(() => client.begin(VAULT, CONTENT, 0, 100), DocumentContentTransportError);
    await assert.rejects(() => client.begin(VAULT, CONTENT, 251, 100), DocumentContentTransportError);
    await assert.rejects(() => client.begin(VAULT, CONTENT, 1, 0), DocumentContentTransportError);
    await assert.rejects(() => client.begin(VAULT, CONTENT, 1, 250_000_001), DocumentContentTransportError);
}

{
    const { client } = transport(() => status(409));
    await assert.rejects(() => client.begin(VAULT, CONTENT, 1, 100), DocumentContentConflictError);
}

// ---- putChunk -------------------------------------------------------------------------------------

{
    const { calls, client } = transport(() => ok(null));
    const envelope = Uint8Array.from({ length: 200 }, (_, index) => index);
    await client.putChunk(VAULT, CONTENT, 0, envelope);
    const [, call] = calls;
    assert.equal(call.path, `${CONTENT_URL}/chunks/0`);
    assert.equal(call.method, "PUT");
    assert.equal(call.headers["Content-Type"], "application/octet-stream");
    assert.equal(call.headers["RequestVerificationToken"], "synthetic-antiforgery-token");
    // The block's own bytes already make a repeated write safe: no Idempotency-Key is spent on this route.
    assert.equal("Idempotency-Key" in call.headers, false);
    assert.equal(call.body, envelope);
}

{
    const { client } = transport(() => ok(null));
    await assert.rejects(() => client.putChunk(VAULT, CONTENT, 0, new Uint8Array()), DocumentContentTransportError);
    await assert.rejects(() => client.putChunk(VAULT, CONTENT, 0, new Uint8Array(1024 * 1024 + 95)), DocumentContentTransportError);
    await assert.rejects(() => client.putChunk(VAULT, CONTENT, -1, new Uint8Array(100)), DocumentContentTransportError);
    await assert.rejects(() => client.putChunk(VAULT, CONTENT, 250, new Uint8Array(100)), DocumentContentTransportError);
}

{
    const { client } = transport(() => status(409));
    await assert.rejects(() => client.putChunk(VAULT, CONTENT, 0, new Uint8Array(100)), DocumentContentConflictError);
}

{
    const { client } = transport(() => status(413));
    await assert.rejects(() => client.putChunk(VAULT, CONTENT, 0, new Uint8Array(100)), DocumentContentConflictError);
}

// ---- commit -----------------------------------------------------------------------------------

{
    const { calls, client } = transport(() => ok(null));
    const header = Uint8Array.of(1, 2, 3, 4);
    await client.commit(VAULT, CONTENT, header);
    const [, call] = calls;
    assert.equal(call.path, `${CONTENT_URL}/commit`);
    assert.equal(call.method, "POST");
    assert.equal(typeof call.headers["Idempotency-Key"], "string");
    assert.equal(JSON.parse(call.body).header, toBase64Url(header));
}

{
    const { client } = transport(() => status(409));
    await assert.rejects(() => client.commit(VAULT, CONTENT, Uint8Array.of(1)), DocumentContentConflictError);
}

// ---- getMetadata -----------------------------------------------------------------------------

{
    const { calls, client } = transport(() => ok({ state: "committed", totalChunks: 2, totalContentBytes: 2_500_000, header: toBase64Url(Uint8Array.of(9, 9)) }));
    const metadata = await client.getMetadata(VAULT, CONTENT);
    const [call] = calls;
    assert.equal(call.path, CONTENT_URL);
    assert.equal(call.method, "GET");
    assert.equal("RequestVerificationToken" in call.headers, false, "a read never needs the antiforgery token");
    assert.equal(metadata.state, "committed");
    assert.equal(metadata.totalChunks, 2);
    assert.equal(metadata.totalContentBytes, 2_500_000);
    assert.deepEqual(metadata.header, Uint8Array.of(9, 9));
}

{
    const { client } = transport(() => ok({ state: "uploading", totalChunks: 1, totalContentBytes: 100, header: null }));
    const metadata = await client.getMetadata(VAULT, CONTENT);
    assert.equal(metadata.header, null);
}

for (const malformed of [
    { state: "unknown", totalChunks: 1, totalContentBytes: 100, header: null },
    { state: "committed", totalChunks: 0, totalContentBytes: 100, header: null },
    { state: "committed", totalChunks: 1, totalContentBytes: 0, header: null },
    { state: "committed", totalChunks: 1, totalContentBytes: 100, header: 5 }
]) {
    const { client } = transport(() => ok(malformed));
    await assert.rejects(() => client.getMetadata(VAULT, CONTENT), DocumentContentTransportError, JSON.stringify(malformed));
}

{
    const { client } = transport(() => status(404));
    await assert.rejects(() => client.getMetadata(VAULT, CONTENT), DocumentContentSessionError);
}

// ---- getChunk -----------------------------------------------------------------------------------

{
    const bytes = Uint8Array.from({ length: 150 }, (_, index) => index);
    const { calls, client } = transport(() => ok(bytes.buffer));
    const result = await client.getChunk(VAULT, CONTENT, 1);
    const [call] = calls;
    assert.equal(call.path, `${CONTENT_URL}/chunks/1`);
    assert.equal(call.method, "GET");
    assert.deepEqual(result, bytes);
}

{
    const { client } = transport(() => ok(new ArrayBuffer(0)));
    await assert.rejects(() => client.getChunk(VAULT, CONTENT, 0), DocumentContentTransportError);
}

{
    const { client } = transport(() => status(404));
    await assert.rejects(() => client.getChunk(VAULT, CONTENT, 0), DocumentContentSessionError);
}

// ---- abort -----------------------------------------------------------------------------------

{
    const { calls, client } = transport(() => ok(null));
    await client.abort(VAULT, CONTENT);
    const [, call] = calls;
    assert.equal(call.path, CONTENT_URL);
    assert.equal(call.method, "DELETE");
    assert.equal(typeof call.headers["Idempotency-Key"], "string");
}

{
    const { client } = transport(() => status(409));
    await assert.rejects(() => client.abort(VAULT, CONTENT), DocumentContentConflictError);
}

console.log("Document content transport tests passed.");
