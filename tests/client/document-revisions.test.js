// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { createRevisionStore, mayApplyEdit } from "../../src/PocketVault.Web/Client/security/document-metadata.js";

const client = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const between = (from, to) => client.slice(client.indexOf(from), client.indexOf(to));

// Dados sintéticos apenas.
const ID = "11111111-1111-4111-8111-111111111111";

test("createRevisionStore guarda, devolve, apaga e limpa por documentId", () => {
    const store = createRevisionStore();
    assert.equal(store.get(ID), null);
    store.set(ID, { recordId: "rec", revision: 5n });
    assert.deepEqual(store.get(ID), { recordId: "rec", revision: 5n });
    store.set(ID, { recordId: "rec", revision: 6n });
    assert.equal(store.get(ID).revision, 6n);
    store.delete(ID);
    assert.equal(store.get(ID), null);
    store.set(ID, { recordId: "rec", revision: 1n });
    store.clear();
    assert.equal(store.get(ID), null);
});

test("createRevisionStore aceita o recordId real do transporte (Uint8Array)", () => {
    const store = createRevisionStore();
    store.set(ID, { recordId: new Uint8Array(16).fill(3), revision: 7n });
    assert.equal(store.get(ID).revision, 7n);
    assert.throws(() => store.set(ID, { recordId: new Uint8Array(0), revision: 1n }), /recordId/);
});

test("createRevisionStore recusa entradas sem recordId ou revisão", () => {
    const store = createRevisionStore();
    assert.throws(() => store.set(ID, { recordId: "", revision: 1n }), /recordId/);
    assert.throws(() => store.set(ID, { recordId: "r" }), /revision/);
    assert.throws(() => store.set(ID, null), /recordId/);
});

test("mayApplyEdit só aceita o mesmo cofre desbloqueado, em edição, com o mesmo documento", () => {
    const ok = { sameGeneration: true, state: "unlocked", mode: "edit-document", sameTarget: true };
    assert.equal(mayApplyEdit(ok), true);
    for (const patch of [{ sameGeneration: false }, { state: "locked" }, { mode: "view" }, { sameTarget: false }])
        assert.equal(mayApplyEdit({ ...ok, ...patch }), false);
});

test("a revisão conhecida é guardada ao carregar e depois de cada gravação", () => {
    assert.match(client, /const documentRevisions = createRevisionStore\(\)/);
    const load = between("async function loadRecords", "// --- The screens before the vault opens");
    assert.match(load, /documentRevisions\.clear\(\)/);
    assert.match(load, /rememberDocumentRevision\(/);
    assert.match(client, /documentRevisions\.set\(documentGuid/);
    const upload = between("async function uploadDocumentFlow", "async function downloadSelectedDocument");
    assert.match(upload, /await documentsClient\.create\(/);
    assert.match(upload, /rememberDocumentRevision\(/);
});

test("editar e substituir enviam a revisão conhecida, sem consulta fresca antes do update", () => {
    for (const [from, to] of [["async function submitDocumentEdit", "async function resolveDocumentConflict"],
        ["async function replaceSelectedDocument", "async function deleteDocument"]]) {
        const body = between(from, to);
        assert.match(body, /documentRevisions\.get\(/, from);
        // Cloud/Sync: o update passa a levar também a ligação ao conteúdo (ContentId) como argumentos finais; a revisão
        // conhecida continua a ser o que garante o 409 numa alteração noutro dispositivo.
        assert.match(body, /documentsClient\.update\(vaultIdentifier, known\.recordId, known\.revision, envelope(\)|,)/, from);
        assert.match(body, /rememberDocumentRevision\(/, from);
        const update = body.indexOf("documentsClient.update(");
        const lookup = body.indexOf("findCurrentRecord(");
        assert.ok(lookup === -1 || lookup > update, `${from}: findCurrentRecord só depois do update (caminho de erro)`);
    }
});

test("o conflito consulta o servidor e atualiza a revisão guardada", () => {
    const resolve = between("async function resolveDocumentConflict", "async function replaceSelectedDocument");
    assert.match(resolve, /findCurrentRecord\(documentsClient, /);
    const keep = resolve.slice(resolve.indexOf("if (keepMine)"), resolve.indexOf("} else {"));
    assert.match(keep, /rememberDocumentRevision\(/);
    const server = resolve.slice(resolve.indexOf("} else {"), resolve.indexOf("} catch (error)"));
    assert.match(server, /rememberDocumentRevision\(/);
    assert.match(server, /session\.decryptDocumentMetadata\(/);
});

test("apagar e bloquear retiram a revisão conhecida", () => {
    const del = between("async function deleteDocument", "// --- Selecting");
    assert.match(del, /documentRevisions\.delete\(/);
    const reset = between("function reset()", "// --- Loading what the snapshot holds");
    assert.match(reset, /documentRevisions\.clear\(\)/);
});

test("guardar depois de navegar: só junta à lista e avisa, sem tocar na seleção", () => {
    for (const [from, to] of [["async function submitDocumentEdit", "async function resolveDocumentConflict"],
        ["async function resolveDocumentConflict", "async function replaceSelectedDocument"]]) {
        const body = between(from, to);
        assert.match(body, /mayApplyEdit\(/, from);
        assert.match(body, /mergeSavedDocument\(/, from);
    }
    const merge = between("function mergeSavedDocument", "async function submitDocumentEdit");
    assert.match(merge, /documents = byFileName\(/);
    assert.match(merge, /renderList\(/);
    assert.match(merge, /documentNoticeShow\(/);
    assert.doesNotMatch(merge, /showDocument\(|selectedDocument =|closeDrawer|clearDrawer/);
});

test("Apagar fica desativado durante a substituição e é reposto no fim e no bloqueio", () => {
    const replace = between("async function replaceSelectedDocument", "async function deleteDocument");
    assert.match(replace, /e\.documentDelete\.disabled = true/);
    assert.match(replace, /e\.documentDelete\.disabled = false/);
    const reset = between("function reset()", "// --- Loading what the snapshot holds");
    assert.match(reset, /e\.documentDelete\.disabled = false/);
});

test("o botão de guardar tem nome acessível «Guardar» e aria-keyshortcuts", () => {
    const line = razor.split("\n").find(l => l.includes("data-vault-document-edit-save"));
    assert.match(line, /aria-label="Guardar"/);
    assert.match(line, /aria-keyshortcuts="Control\+S"/);
    assert.match(line, /title="Guardar \(Ctrl\+S\)"/);
});

test("o 409 ao substituir diz a verdade: sem «Tenta outra vez», com o caminho (bloquear e reabrir)", () => {
    const body = between("async function replaceSelectedDocument", "async function deleteDocument");
    const at = body.indexOf("VaultRecordConflictError");
    const message = body.slice(at, body.indexOf(": \"Não foi possível substituir o conteúdo.\"", at));
    assert.doesNotMatch(message, /Tenta outra vez/);
    assert.match(message, /Bloqueia e abre o cofre outra vez/);
    assert.match(body, /revisão conhecida/i);
    assert.doesNotMatch(client.slice(client.indexOf("/// Substitui o conteúdo"), client.indexOf("async function replaceSelectedDocument")), /com a\s+revisão atual/);
});

test("cada edição de documento tem identidade e o formulário fica bloqueado durante a gravação", () => {
    assert.match(client, /let documentEditOperation = 0/);
    assert.match(client, /const documentSavesInFlight = new Set\(\)/);
    const submit = between("async function submitDocumentEdit", "async function resolveDocumentConflict");
    const resolve = between("async function resolveDocumentConflict", "async function replaceSelectedDocument");
    for (const body of [submit, resolve]) {
        assert.match(body, /const isCurrent = \(\) => operation === documentEditOperation/);
        assert.match(body, /setDocumentEditBusy\(true\)/);
        assert.match(body, /isCurrent\(\) && mode === "edit-document"\) settleDocumentEditControls\(\)/);
    }
    assert.match(submit, /staleDocumentNotice\(target\)/);
    assert.match(between("function setDocumentEditBusy", "function refreshDocumentDirty"), /documentNameInput, e\.documentDescriptionInput\]\) control\.disabled = busy/);
});

test("com o painel de conflito à vista os campos ficam bloqueados; a gravação tardia limpa o conflito", () => {
    const settle = between("function settleDocumentEditControls", "function refreshDocumentDirty");
    assert.match(settle, /if \(documentConflict\)/);
    assert.match(settle, /documentNameInput\.disabled = true/);
    const complete = between("function completeEditSave", "function staleDocumentNotice");
    assert.match(complete, /documentConflict = null/);
    assert.match(complete, /documentEditConflict\.hidden = true/);
    assert.match(complete, /e\.documentName\.textContent = saved\.fileName/);
    const resolve = between("async function resolveDocumentConflict", "async function replaceSelectedDocument");
    assert.ok(resolve.indexOf("if (!isCurrent()) { staleDocumentNotice(target); return; }") < resolve.indexOf("documentsClient.update("));
});
