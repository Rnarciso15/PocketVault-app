// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import {
    createVaultRecordsClient,
    guidToIdentifier,
    identifierToGuid,
    VaultRecordConflictError,
    VaultRecordSessionError,
    VaultRecordTransportError
} from "../../src/PocketVault.Web/Client/security/vault-records-transport.js";

const VAULT = Uint8Array.from({ length: 16 }, (_, index) => index + 1);
const VAULT_GUID = "01020304-0506-0708-090a-0b0c0d0e0f10";
const RECORD = Uint8Array.from({ length: 16 }, (_, index) => 0xf0 - index);
const RECORD_GUID = "f0efeeed-eceb-eae9-e8e7-e6e5e4e3e2e1";

// PVLT identifiers are big-endian, so the hex of the bytes is the GUID text itself.
// Nothing in this increment may reorder those bytes on the way to a route.
assert.equal(identifierToGuid(VAULT), VAULT_GUID);
assert.equal(identifierToGuid(RECORD), RECORD_GUID);
assert.deepEqual(guidToIdentifier(VAULT_GUID), VAULT);
assert.deepEqual(guidToIdentifier(RECORD_GUID), RECORD);
assert.deepEqual(guidToIdentifier(identifierToGuid(RECORD)), RECORD);

for (const value of ["", "not-a-guid", RECORD_GUID.toUpperCase(), RECORD_GUID.replaceAll("-", ""), "00000000-0000-0000-0000-000000000000", null]) {
    assert.throws(() => guidToIdentifier(value), VaultRecordTransportError, `${value} is not a canonical identifier`);
}

for (const value of [new Uint8Array(16), Uint8Array.of(1, 2, 3), "bytes", null]) {
    assert.throws(() => identifierToGuid(value), VaultRecordTransportError);
}

function transport(handler, recordType = "notes") {
    const calls = [];
    const client = createVaultRecordsClient(recordType, {
        fetch: async (path, init) => {
            calls.push({ path, method: init.method, body: init.body ?? null, headers: init.headers ?? {}, cache: init.cache, credentials: init.credentials });
            if (path === "/api/auth/antiforgery") {
                return { ok: true, status: 200, async json() { return { requestToken: "synthetic-antiforgery-token" }; } };
            }
            return handler(path, init);
        }
    });
    return { calls, client };
}

const ok = body => ({ ok: true, status: 200, async json() { return body; } });
const status = value => ({ ok: false, status: value, async json() { throw new Error("no body"); } });
const page = (records, nextAfter = null) => ({ records, nextAfter });

// Revisions cross the wire as canonical decimal text and live in the client as BigInt. The range
// reaches 2^62 and a JavaScript number is only exact to 2^53-1, so a JSON number could not carry a
// revision written by the Desktop without silently dropping its low bits.
const MAXIMUM_REVISION = 1n << 62n;
const LISTED = "901774330886512004";
const EXPECTED = "8112995004117201";

function sentRevision(body, name = "revision") {
    const value = JSON.parse(body)[name];
    assert.equal(typeof value, "string", `${name} is text, never a JSON number`);
    assert.match(value, /^[1-9][0-9]{0,18}$/, `${name} is canonical decimal`);
    const parsed = BigInt(value);
    assert.ok(parsed >= 1n && parsed <= MAXIMUM_REVISION, `${name} is inside 1..2^62`);
    return parsed;
}

{
    const { calls, client } = transport(() => ok(page([{ recordId: RECORD_GUID, revision: LISTED, envelope: "AQIDBA" }])));
    const listed = await client.list(VAULT);
    assert.equal(calls[0].path, `/api/vaults/${VAULT_GUID}/records/notes?limit=100`);
    assert.equal(calls[0].method, "GET");
    assert.equal(calls[0].credentials, "same-origin");
    assert.equal(calls[0].cache, "no-store");
    assert.equal(calls[0].body, null, "a list never carries a body");
    assert.equal(listed.length, 1);
    assert.equal(listed[0].revision, BigInt(LISTED));
    assert.deepEqual(listed[0].recordId, RECORD);
    assert.deepEqual(listed[0].envelope, Uint8Array.of(1, 2, 3, 4));
}

{
    // A revision at the very top of the range survives the round trip. Read as a JSON number it
    // would come back as 4611686018427387904 minus its lost precision, and the CAS would never match.
    const { client } = transport(() => ok(page([{ recordId: RECORD_GUID, revision: MAXIMUM_REVISION.toString(), envelope: "AQ" }])));
    const [listed] = await client.list(VAULT);
    assert.equal(listed.revision, MAXIMUM_REVISION);
    assert.equal(listed.revision.toString(), "4611686018427387904");
}

{
    const { calls, client } = transport(() => ok({ recordId: RECORD_GUID, revision: LISTED }));
    const created = await client.create(VAULT, RECORD, Uint8Array.of(1, 2, 3, 4));
    assert.equal(created.revision, BigInt(LISTED));
    const post = calls.at(-1);
    assert.equal(post.method, "POST");
    assert.equal(post.headers.RequestVerificationToken, "synthetic-antiforgery-token", "mutations carry the antiforgery token");
    assert.match(post.headers["Idempotency-Key"], /^[0-9a-f-]{36}$/i, "a mutation carries an Idempotency-Key (ADR-0036)");
    assert.equal(post.headers["X-PV-Client-Capability"], "1", "a create declares the client capability (ADR-0063)");
    sentRevision(post.body);
    assert.deepEqual(Object.keys(JSON.parse(post.body)).sort(), ["envelope", "recordId", "revision"]);
    assert.equal(JSON.parse(post.body).recordId, RECORD_GUID);
    assert.equal(JSON.parse(post.body).envelope, "AQIDBA", "a create carries only operational metadata and the sealed envelope");
    assert.equal(calls[0].path, "/api/auth/antiforgery", "the token is requested before the mutation");
}

{
    // The client chooses the revision; the server neither generates nor increments one. Two
    // creates in a row must not produce the same value, and never a counter.
    const seen = new Set();
    const { calls, client } = transport(() => ok({ recordId: RECORD_GUID, revision: LISTED }));
    for (let attempt = 0; attempt < 32; attempt += 1) {
        await client.create(VAULT, RECORD, Uint8Array.of(1));
        seen.add(sentRevision(calls.at(-1).body).toString());
    }

    assert.equal(seen.size, 32, "a generated revision is random, not a sequence");
    assert.ok([...seen].every(value => BigInt(value) > 1000n), "32 draws landing in the low range would mean the generator is not 62-bit");
}

{
    const { calls, client } = transport(() => ok({ recordId: RECORD_GUID, revision: LISTED }));
    const updated = await client.update(VAULT, RECORD, BigInt(EXPECTED), Uint8Array.of(9));
    assert.equal(updated.revision, BigInt(LISTED));
    const put = calls.at(-1);
    assert.equal(put.path, `/api/vaults/${VAULT_GUID}/records/notes/${RECORD_GUID}`);
    assert.equal(put.method, "PUT");
    assert.equal(JSON.parse(put.body).expectedRevision, EXPECTED);
    assert.equal(JSON.parse(put.body).envelope, "CQ");
    assert.notEqual(sentRevision(put.body), BigInt(EXPECTED), "the new revision is never the one it replaces");
}

{
    const { calls, client } = transport(() => ({ ok: true, status: 204, async json() { throw new Error("no body"); } }));
    await client.remove(VAULT, RECORD, BigInt(EXPECTED));
    const remove = calls.at(-1);
    assert.equal(remove.method, "DELETE");
    assert.equal(JSON.parse(remove.body).expectedRevision, EXPECTED, "a delete is a compare-and-swap, never an unconditional removal");
    assert.ok(remove.headers["Idempotency-Key"], "a delete carries an Idempotency-Key too");
    // ADR-0063 (modo observação): toda a escrita declara a capacidade; a declaração é opcional para o servidor.
    assert.equal(remove.headers["X-PV-Client-Capability"], "1", "a delete declares the client capability");
    sentRevision(remove.body);
}

{
    // Two independent writes never share a key by accident: each carries its own, drawn fresh.
    const { calls, client } = transport(() => ok({ recordId: RECORD_GUID, revision: LISTED }));
    await client.create(VAULT, RECORD, Uint8Array.of(1));
    await client.create(VAULT, RECORD, Uint8Array.of(2));
    const [first, second] = calls.filter(call => call.method === "POST");
    assert.notEqual(first.headers["Idempotency-Key"], second.headers["Idempotency-Key"]);
}

{
    // A caller that wants a retry of the very same write to be recognised as such supplies its own
    // key, and this module reuses exactly what it is given rather than generating one anyway.
    const client = createVaultRecordsClient("notes", {
        idempotencyKey: () => "fixed-retry-key",
        fetch: async (path, init) => path === "/api/auth/antiforgery"
            ? { ok: true, status: 200, async json() { return { requestToken: "t" }; } }
            : ok({ recordId: RECORD_GUID, revision: LISTED })
    });
    await client.create(VAULT, RECORD, Uint8Array.of(1));
    // A second call through the same client, with the same injected key, must carry it again.
    const client2 = createVaultRecordsClient("notes", {
        idempotencyKey: () => "fixed-retry-key",
        fetch: async (path, init) => {
            if (path === "/api/auth/antiforgery") return { ok: true, status: 200, async json() { return { requestToken: "t" }; } };
            assert.equal(init.headers["Idempotency-Key"], "fixed-retry-key");
            return ok({ recordId: RECORD_GUID, revision: LISTED });
        }
    });
    await client2.create(VAULT, RECORD, Uint8Array.of(1));
}

{
    // A GET never carries an Idempotency-Key: it is not a write, and there is nothing to repeat safely.
    const { calls, client } = transport(() => ok(page([])));
    await client.list(VAULT);
    assert.equal(calls[0].headers["Idempotency-Key"], undefined);
    assert.equal(calls[0].headers["X-PV-Client-Capability"], undefined, "a read does not declare a capability");
}

{
    const firstGuid = "00000000-0000-0000-0000-000000000001";
    const secondGuid = "00000000-0000-0000-0000-000000000002";
    const thirdGuid = "00000000-0000-0000-0000-000000000003";
    const responses = [
        page([
            { recordId: firstGuid, revision: LISTED, envelope: "AQ" },
            { recordId: secondGuid, revision: LISTED, envelope: "Ag" }
        ], secondGuid),
        page([{ recordId: thirdGuid, revision: LISTED, envelope: "Aw" }])
    ];
    const { calls, client } = transport(() => ok(responses.shift()));

    const listed = await client.list(VAULT);

    assert.equal(listed.length, 3, "list drains all pages and keeps the complete-array result");
    assert.deepEqual(listed.map(record => record.id), [firstGuid, secondGuid, thirdGuid]);
    assert.equal(calls.length, 2, "the continuation request is sent only after page one resolves");
    assert.equal(calls[0].path, `/api/vaults/${VAULT_GUID}/records/notes?limit=100`);
    assert.equal(calls[1].path, `/api/vaults/${VAULT_GUID}/records/notes?after=${secondGuid}&limit=100`);
}

for (const [name, responses] of [
    ["malformed", [page([{ recordId: RECORD_GUID, revision: LISTED, envelope: "AQ" }], "not-a-guid")]],
    ["repeated", [page([{ recordId: "00000000-0000-0000-0000-000000000001", revision: LISTED, envelope: "AQ" }], "00000000-0000-0000-0000-000000000001"), page([], "00000000-0000-0000-0000-000000000001")]],
    ["non-advancing", [page([{ recordId: "00000000-0000-0000-0000-000000000002", revision: LISTED, envelope: "AQ" }], "00000000-0000-0000-0000-000000000002"), page([], "00000000-0000-0000-0000-000000000001")]]
]) {
    const { client } = transport(() => ok(responses.shift()));
    await assert.rejects(() => client.list(VAULT), VaultRecordTransportError, `${name} continuation is rejected`);
}

{
    const oversizedPage = Array.from({ length: 101 }, (_, index) => ({
        recordId: `00000000-0000-0000-0000-${String(index + 1).padStart(12, "0")}`,
        revision: LISTED,
        envelope: "AQ"
    }));
    const { client } = transport(() => ok(page(oversizedPage)));
    await assert.rejects(() => client.list(VAULT), VaultRecordTransportError,
        "a page cannot exceed the requested limit of 100 records");
}

for (const rejected of [1, 1.5, 0n, -1n, MAXIMUM_REVISION + 1n, "7", null, undefined]) {
    // Only a BigInt inside the range may be offered as the expected revision. A number would be
    // the very representation that cannot carry the whole range.
    const { client } = transport(() => ok({ recordId: RECORD_GUID, revision: LISTED }));
    await assert.rejects(() => client.update(VAULT, RECORD, rejected, Uint8Array.of(1)), VaultRecordTransportError,
        `${String(rejected)} is not a usable expected revision`);
}

{
    const { client } = transport(() => status(409));
    await assert.rejects(() => client.update(VAULT, RECORD, 1n, Uint8Array.of(1)), VaultRecordConflictError, "409 is a conflict, not a transport failure");
    await assert.rejects(() => client.remove(VAULT, RECORD, 1n), VaultRecordConflictError);
}

for (const value of [401, 404]) {
    const { client } = transport(() => status(value));
    await assert.rejects(() => client.list(VAULT), VaultRecordSessionError, `${value} is an authorization outcome`);
}

for (const value of [400, 500, 503]) {
    const { client } = transport(() => status(value));
    await assert.rejects(() => client.list(VAULT), VaultRecordTransportError);
}

{
    const { client } = transport(() => { throw new Error("synthetic network failure"); });
    await assert.rejects(() => client.list(VAULT), VaultRecordTransportError);
}

{
    // The route vocabulary is closed: a client cannot address anything the W2C group rejects.
    const { calls, client } = transport((path, init) => ok(init.method === "GET" ? page([]) : { recordId: RECORD_GUID, revision: LISTED }), "entries");
    assert.equal(client.recordType, "entries");
    await client.list(VAULT);
    assert.equal(calls[0].path, `/api/vaults/${VAULT_GUID}/records/entries?limit=100`);
    await client.update(VAULT, RECORD, BigInt(EXPECTED), Uint8Array.of(1));
    assert.equal(calls.at(-1).path, `/api/vaults/${VAULT_GUID}/records/entries/${RECORD_GUID}`);
    for (const value of ["folders", "", "Notes", null, undefined]) {
        assert.throws(() => createVaultRecordsClient(value, { fetch: async () => ok(page([])) }), VaultRecordTransportError, `${value} is not a record type`);
    }
}

{
    // Documents are a real record type, exactly like entries and notes: the closed
    // vocabulary must accept it, or the whole vault page fails to even construct its clients.
    const { calls, client } = transport((path, init) => ok(init.method === "GET" ? page([]) : { recordId: RECORD_GUID, revision: LISTED }), "documents");
    assert.equal(client.recordType, "documents");
    await client.list(VAULT);
    assert.equal(calls[0].path, `/api/vaults/${VAULT_GUID}/records/documents?limit=100`);
}

for (const body of [
    [{ recordId: RECORD_GUID, revision: LISTED, envelope: "AQIDBA", extra: 1 }],
    [{ recordId: RECORD_GUID, revision: "0", envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: "01", envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: " 1", envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: "-1", envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: "1.5", envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: "4611686018427387905", envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: 1, envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: "1", envelope: "AQIDBA=" }],
    [{ recordId: RECORD_GUID, revision: "1", envelope: "" }],
    [{ recordId: "not-a-guid", revision: "1", envelope: "AQIDBA" }],
    [{ recordId: RECORD_GUID, revision: "1", envelope: "AQIDBA" }, { recordId: RECORD_GUID, revision: "2", envelope: "AQ" }],
    { recordId: RECORD_GUID, revision: "1", envelope: "AQ" }
]) {
    const { client } = transport(() => ok(Array.isArray(body) ? page(body) : body));
    await assert.rejects(() => client.list(VAULT), VaultRecordTransportError, `${JSON.stringify(body)} is rejected`);
}

const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-records-transport.js", import.meta.url), "utf8");
const sourceWithoutContentReferences = source.replaceAll("previousContentId", "").replaceAll("contentId", "");
for (const forbidden of ["localStorage", "sessionStorage", "indexedDB", "document.cookie", "console.", "innerHTML", "title", "content", "category"]) {
    assert.equal(sourceWithoutContentReferences.includes(forbidden), false, `the record transport must not mention ${forbidden}`);
}

console.log("Vault encrypted record transport tests passed.");
