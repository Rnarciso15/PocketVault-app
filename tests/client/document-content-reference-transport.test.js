// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createVaultRecordsClient, guidToIdentifier } from "../../src/PocketVault.Web/Client/security/vault-records-transport.js";

function makeFetch(calls) {
    return async (url, request) => {
        if (url === "/api/auth/antiforgery") return { ok: true, async json() { return { requestToken: "synthetic-antiforgery" }; } };
        calls.push({ url, request });
        return {
            ok: true,
            async json() {
                return { recordId: "11111111-1111-1111-1111-111111111111", revision: "2" };
            }
        };
    };
}

test("transport envia a referência de conteúdo nas mutações de documentos e não nos outros registos", async () => {
    const calls = [];
    const documents = createVaultRecordsClient("documents", {
        fetch: makeFetch(calls), idempotencyKey: () => "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
    });
    const notes = createVaultRecordsClient("notes", {
        fetch: makeFetch(calls), idempotencyKey: () => "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"
    });
    const vaultId = guidToIdentifier("22222222-2222-4222-8222-222222222222");
    const recordId = guidToIdentifier("33333333-3333-4333-8333-333333333333");
    const previousContentId = guidToIdentifier("44444444-4444-4444-8444-444444444444");
    const contentId = guidToIdentifier("55555555-5555-4555-8555-555555555555");

    await documents.create(vaultId, recordId, new Uint8Array([1]), contentId);
    await documents.update(vaultId, recordId, 1n, new Uint8Array([2]), previousContentId, contentId);
    await documents.remove(vaultId, recordId, 2n, contentId);
    await notes.create(vaultId, recordId, new Uint8Array([3]));

    const bodies = calls.map(({ request }) => request.body === undefined ? null : JSON.parse(request.body));
    assert.equal(bodies[0].contentId, "55555555-5555-4555-8555-555555555555");
    assert.equal(bodies[1].previousContentId, "44444444-4444-4444-8444-444444444444");
    assert.equal(bodies[1].contentId, "55555555-5555-4555-8555-555555555555");
    assert.equal(bodies[2].contentId, "55555555-5555-4555-8555-555555555555");
    assert.equal(Object.hasOwn(bodies[3], "contentId"), false);
});
