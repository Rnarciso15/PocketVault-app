// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createAutofillVaultOperations } from "../src/offscreen/autofill-operations.js";
import { validatePopupMessage, validateInlineMenuMessage } from "../src/protocol/validate-message.js";

const entryId = "123e4567-e89b-12d3-a456-426614174000";
const vaultId = "223e4567-e89b-12d3-a456-426614174000";
const encoded = value => btoa(value).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");

function entry(overrides = {}) {
    return { name: "Banco Exemplo", username: "ana@example.test", password: "synthetic-secret", url: "https://banco.example.com/entrar", notes: "synthetic-note", ...overrides };
}

test("a pesquisa devolve só nome, utilizador e host, sem password nem notas, e ignora maiúsculas", async () => {
    const session = { isUnlocked: true, async decryptEntry() { return entry(); } };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => 3 });
    const base = { generation: 3, entries: [{ entryId, envelope: encoded("opaque") }] };
    for (const query of ["BANCO", "ana@", "banco.example"]) {
        const result = await operations.searchEntries({ ...base, query });
        assert.deepEqual(result, [{ entryId, name: "Banco Exemplo", username: "ana@example.test", credentialHost: "banco.example.com" }]);
        assert.equal(JSON.stringify(result).includes("synthetic-secret"), false);
        assert.equal(JSON.stringify(result).includes("synthetic-note"), false);
    }
    assert.deepEqual(await operations.searchEntries({ ...base, query: "inexistente" }), []);
});

test("a pesquisa recusa cofre bloqueado, geração antiga e pedidos fora dos limites", async () => {
    let unlocked = true;
    const session = { get isUnlocked() { return unlocked; }, async decryptEntry() { return entry(); } };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => 3 });
    const base = { generation: 3, query: "banco", entries: [{ entryId, envelope: encoded("opaque") }] };
    await assert.rejects(operations.searchEntries({ ...base, generation: 2 }), /OPERATION_STALE/);
    await assert.rejects(operations.searchEntries({ ...base, entries: [base.entries[0], base.entries[0]] }), /INVALID_REQUEST/);
    await assert.rejects(operations.searchEntries({ ...base, query: "x".repeat(101) }), /INVALID_REQUEST/);
    unlocked = false;
    await assert.rejects(operations.searchEntries(base), /VAULT_LOCKED/);
});

test("copiar a password de um resultado usa o ciclo preparar/confirmar com prazo e limpa-se ao bloquear", async () => {
    let generation = 5;
    const copied = [];
    const session = { isUnlocked: true, async decryptEntry() { return entry({ url: "https://outro-site.example.org" }); } };
    const operations = createAutofillVaultOperations({ session, getGeneration: () => generation, now: () => 100, copyToClipboard: value => { copied.push(value); return true; } });
    const request = { operationId: "search_copy_operation_1", generation, entryId, envelope: encoded("opaque") };
    assert.deepEqual(await operations.prepareSearchPasswordCopy(request), { operationId: request.operationId, generation });
    assert.equal(operations.commitCredentialPasswordCopy({ operationId: request.operationId, generation }), true);
    assert.deepEqual(copied, ["synthetic-secret"]);
    // Uma operação preparada não sobrevive ao bloqueio.
    await operations.prepareSearchPasswordCopy({ ...request, operationId: "search_copy_operation_2" });
    operations.invalidate();
    generation = 6;
    assert.equal(operations.commitCredentialPasswordCopy({ operationId: "search_copy_operation_2", generation }), false);
    assert.equal(copied.length, 1);
});

const runtime = { id: "abcdefghijklmnopabcdefghijklmnop", getURL: path => `chrome-extension://abcdefghijklmnopabcdefghijklmnop/${path}` };
const popupSender = { id: runtime.id, url: runtime.getURL("popup/index.html") };
const msg = (type, fields = {}) => ({ protocolVersion: 1, requestId: `req_${type}_1`, type, ...fields });

test("o protocolo valida a pesquisa e a cópia de resultados, só para o popup", () => {
    const ok = validatePopupMessage(msg("SEARCH_CREDENTIALS", { vaultId, query: "banco" }), popupSender, runtime);
    assert.equal(ok?.query, "banco");
    assert.equal(validatePopupMessage(msg("SEARCH_CREDENTIALS", { vaultId, query: "" }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(msg("SEARCH_CREDENTIALS", { vaultId, query: "x".repeat(101) }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(msg("SEARCH_CREDENTIALS", { vaultId, query: "a", extra: 1 }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(msg("COPY_SEARCH_PASSWORD", { vaultId, entryId }), popupSender, runtime)?.entryId, entryId);
    assert.equal(validatePopupMessage(msg("COPY_SEARCH_PASSWORD", { vaultId, entryId: "nope" }), popupSender, runtime), null);
    const frame = { id: runtime.id, url: runtime.getURL("inline/menu.html"), tab: { id: 1 }, frameId: 3 };
    for (const type of ["SEARCH_CREDENTIALS", "COPY_SEARCH_PASSWORD"]) {
        assert.equal(validateInlineMenuMessage(msg(type, { vaultId, query: "a", entryId }), frame, runtime), null, `${type} não é aceite no menu embutido`);
    }
});
