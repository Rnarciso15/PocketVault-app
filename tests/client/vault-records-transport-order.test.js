// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import {
    compareSqlServerGuid, createVaultRecordsClient, guidToIdentifier
} from "../../src/PocketVault.Web/Client/security/vault-records-transport.js";

// Ids sintéticos, em ordem ASCENDENTE de uniqueidentifier do SQL Server (os seis últimos bytes primeiro) e,
// de propósito, FORA de ordem lexicográfica do texto (observado numa LocalDB real: e3e9…, cebc…, ab4b…).
const SQL_ORDER = [
    "e3e9e08f-7b69-3534-61d1-280d0d563c88",
    "cebc982c-9d96-3ee4-4e2e-3fd00655ec3e",
    "ab4bff28-07ed-c9ae-b406-5fe2e463c910"
];
const VAULT = guidToIdentifier("22222222-2222-4222-8222-222222222222");

function pages(batches) {
    let call = 0;
    return async (url) => {
        const batch = batches[call++];
        return {
            ok: true, status: 200,
            async json() {
                return { records: batch.map(id => ({ recordId: id, revision: "1", envelope: "AQID" })), nextAfter: batch.length === 0 ? null : (call === batches.length ? null : batch.at(-1)) };
            }
        };
    };
}

test("a chave de ordem reproduz a ordem de GUID do SQL Server, diferente da do texto", () => {
    assert.deepEqual([...SQL_ORDER].sort(compareSqlServerGuid), SQL_ORDER);
    assert.notDeepEqual([...SQL_ORDER].sort(), SQL_ORDER);
    assert.equal(compareSqlServerGuid(SQL_ORDER[0], SQL_ORDER[0]), 0);
});

test("list aceita registos na ordem do servidor (listar, editar, apagar e conflitos dependem deste list)", async () => {
    const client = createVaultRecordsClient("entries", { fetch: pages([SQL_ORDER]) });
    const rows = await client.list(VAULT);
    assert.deepEqual(rows.map(row => row.id), SQL_ORDER);
});

test("list valida o cursor e a continuidade entre páginas na ordem do servidor", async () => {
    const client = createVaultRecordsClient("entries", { fetch: pages([SQL_ORDER.slice(0, 2), SQL_ORDER.slice(2)]) });
    assert.deepEqual((await client.list(VAULT)).map(row => row.id), SQL_ORDER);
});

test("list continua a recusar duplicados, ordem invertida e cursor que recua", async () => {
    await assert.rejects(createVaultRecordsClient("entries", { fetch: pages([[SQL_ORDER[0], SQL_ORDER[0]]]) }).list(VAULT));
    await assert.rejects(createVaultRecordsClient("entries", { fetch: pages([[...SQL_ORDER].reverse()]) }).list(VAULT));
    await assert.rejects(createVaultRecordsClient("entries", { fetch: pages([SQL_ORDER.slice(1, 3), SQL_ORDER.slice(0, 1)]) }).list(VAULT));
});

test("a página da Web não chama o ClipboardGuard local por omissão (a CSP bloqueia-o)", async () => {
    const { readFile } = await import("node:fs/promises");
    const page = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.ok(!page.includes("createClipboardGuardClient"), "sem cliente por omissão");
    assert.match(page, /deps\.clipboardGuard \?\? \{ clearRecentClipboardHistory: async \(\) => false \}/);
});
