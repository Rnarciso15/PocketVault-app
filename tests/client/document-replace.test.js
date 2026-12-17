// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { mayApplyReplacement, withReplacedContent } from "../../src/PocketVault.Web/Client/security/document-metadata.js";

const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const client = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");

const GUID_A = "11111111-1111-4111-8111-111111111111";
const GUID_NEW = "22222222-2222-4222-8222-222222222222";

const original = () => Object.freeze({
    documentId: GUID_A,
    contentId: "33333333-3333-4333-8333-333333333333",
    fileName: "relatorio.pdf",
    description: "Descrição sintética",
    mediaType: "application/pdf",
    sizeBytes: 10,
    contentSha256: new Uint8Array(32).fill(1),
    totalChunks: 1,
    createdUtc: 1_790_000_000_000,
    updatedUtc: 1_790_000_000_000,
    linkedEntryIds: ["44444444-4444-4444-8444-444444444444"],
    ciphertextBytes: 0
});

const uploaded = () => ({
    contentId: GUID_NEW,
    totalContentBytes: 2_500_000,
    plaintextSha256: new Uint8Array(32).fill(7),
    totalChunks: 3
});

test("withReplacedContent aplica o conteúdo novo e preserva nome, descrição, ligações e criação", () => {
    const before = original();
    const next = withReplacedContent(before, uploaded(), { name: "outro.png", type: "image/png" }, 1_793_000_000_000);
    assert.equal(next.contentId, GUID_NEW);
    assert.equal(next.sizeBytes, 2_500_000);
    assert.deepEqual([...next.contentSha256], new Array(32).fill(7));
    assert.equal(next.totalChunks, 3);
    assert.equal(next.mediaType, "image/png");
    assert.equal(next.updatedUtc, 1_793_000_000_000);
    assert.equal(next.fileName, "relatorio.pdf");
    assert.equal(next.description, "Descrição sintética");
    assert.deepEqual(next.linkedEntryIds, before.linkedEntryIds);
    assert.equal(next.createdUtc, before.createdUtc);
    assert.equal(next.documentId, before.documentId);
    assert.equal(next.ciphertextBytes, 0);
    assert.ok(Object.isFrozen(next));
});

test("withReplacedContent não muta o original e usa octet-stream sem tipo", () => {
    const before = original();
    const next = withReplacedContent(before, uploaded(), { name: "x.bin", type: "" }, 1_793_000_000_000);
    assert.notEqual(next, before);
    assert.equal(before.contentId, "33333333-3333-4333-8333-333333333333");
    assert.equal(before.sizeBytes, 10);
    assert.equal(next.mediaType, "application/octet-stream");
});

test("withReplacedContent recusa um SHA-256 que não tenha 32 bytes ou números inválidos", () => {
    const file = { name: "a", type: "text/plain" };
    for (const sha of [new Uint8Array(31), new Uint8Array(33), null, "abc"])
        assert.throws(() => withReplacedContent(original(), { ...uploaded(), plaintextSha256: sha }, file, 1_793_000_000_000), /contentSha256/);
    assert.throws(() => withReplacedContent(original(), { ...uploaded(), totalContentBytes: 0 }, file, 1_793_000_000_000), /sizeBytes/);
    assert.throws(() => withReplacedContent(original(), { ...uploaded(), totalChunks: 0 }, file, 1_793_000_000_000), /totalChunks/);
});

test("o detalhe tem o botão e o input de substituir, só com ícone e nome acessível", () => {
    assert.match(razor, /<button[^>]*data-vault-document-replace(?![-\w])[^>]*aria-label="Substituir conteúdo"[^>]*title="Substituir conteúdo…"[^>]*>\s*<span data-pv-icon="replace"/);
    assert.match(razor, /<input type="file" data-vault-document-replace-input hidden[^>]*\/>/);
});

test("substituir envia o conteúdo novo antes do update e nunca toca no registo se o envio falha", () => {
    const body = client.slice(client.indexOf("async function replaceSelectedDocument"), client.indexOf("async function deleteDocument"));
    assert.ok(body.length > 100);
    const upload = body.indexOf("await uploadDocumentImpl(");
    const update = body.indexOf("documentsClient.update(");
    assert.ok(upload > 0 && update > upload, "update só depois do envio");
    assert.equal(body.split("documentsClient.update(").length - 1, 1);
    assert.match(body, /withReplacedContent\(/);
    assert.doesNotMatch(body, /withEditedMetadata\(/);
    assert.doesNotMatch(body.slice(0, update), /findCurrentRecord\(/);
    assert.match(body, /session\.encryptDocumentMetadata\(/);
    assert.match(body, /known\.revision/);
    assert.match(body, /VaultRecordConflictError/);
    assert.match(body, /sessionLost\(error\)/);
    assert.doesNotMatch(body, /\.abort\(/);
    assert.doesNotMatch(body, /newContentId|committed/);
    // finishDocumentEdit mostra o aviso visível com noticeDocument(message, true)
    assert.match(body, /finishDocumentEdit\(replaced, "Conteúdo substituído\."\)/);
    assert.match(body, /replacingDocument/);
    // o documento mostrado só muda no ramo de sucesso
    assert.equal(body.split("finishDocumentEdit(").length - 1, 1);
    assert.ok(body.indexOf("finishDocumentEdit(") > update);
    assert.doesNotMatch(body, /console\.\w+\(/);
});

test("o input é ligado, o botão fica desativado durante o envio e há limpeza no bloqueio", () => {
    assert.match(client, /documentReplace: required\("\[data-vault-document-replace\]"\)/);
    assert.match(client, /documentReplaceInput: required\("\[data-vault-document-replace-input\]"\)/);
    assert.match(client, /e\.documentReplace\.addEventListener\("click"/);
    assert.match(client, /e\.documentReplaceInput\.addEventListener\("change"/);
    assert.match(client, /e\.documentReplace\.disabled = true/);
    assert.match(client, /e\.documentReplace\.disabled = false/);
});

test("mayApplyReplacement só aceita o mesmo cofre desbloqueado, em vista, com o mesmo documento", () => {
    const ok = { sameGeneration: true, state: "unlocked", mode: "view", sameTarget: true };
    assert.equal(mayApplyReplacement(ok), true);
    for (const patch of [{ sameGeneration: false }, { state: "locked" }, { mode: "edit-document" }, { sameTarget: false }])
        assert.equal(mayApplyReplacement({ ...ok, ...patch }), false);
});

test("guardas após os awaits, aviso pós-commit, F2/edição bloqueados e simetria com o envio", () => {
    const body = client.slice(client.indexOf("async function replaceSelectedDocument"), client.indexOf("async function deleteDocument"));
    assert.equal(body.split("mayApplyReplacement(").length - 1, 1);
    // os awaits depois do envio (cifra e update) são guardados; não há consulta fresca antes do update
    assert.equal(body.split("if (!applicable()) { stale(); return; }").length - 1, 2);
    const afterUpdate = body.slice(body.indexOf("await documentsClient.update("), body.indexOf("} catch (error)"));
    assert.match(afterUpdate, /if \(applicable\(\)\) \{ finishDocumentEdit\(replaced, "Conteúdo substituído\."\); return; \}/);
    assert.equal(body.split("finishDocumentEdit(").length - 1, 1);
    const merge = afterUpdate.slice(afterUpdate.indexOf("return; }") );
    assert.match(merge, /documents = byFileName\(/);
    assert.match(merge, /renderList\(/);
    assert.match(merge, /documentNoticeShow\("Conteúdo substituído\."\)/);
    assert.doesNotMatch(merge, /showDocument\(|selectedDocument =|closeDrawer|clearDrawer/);
    assert.match(body, /documentNoticeShow\("O conteúdo foi enviado, mas o documento mudou entretanto\./);
    assert.match(body, /e\.documentEdit\.disabled = true/);
    assert.match(body, /e\.newButton\.disabled = true/);
    assert.match(body, /replaceController/);
    assert.doesNotMatch(body, /uploadController/);
    assert.match(client, /event\.key === "F2" && !typing && mode === "view" && !replacingDocument/);
    assert.match(client, /if \(replacingDocument \|\| state !== "unlocked"/);
    const upload = client.slice(client.indexOf("async function uploadDocumentFlow"), client.indexOf("async function downloadSelectedDocument"));
    assert.match(upload, /uploadingDocument \|\| replacingDocument/);
    assert.match(upload, /e\.documentReplace\.disabled = true/);
    assert.match(upload, /if \(uploadController === controller\) uploadController = null/);
    assert.match(client, /if \(state !== "unlocked" \|\| uploadingDocument \|\| replacingDocument\) return;/);
});

test("o bloqueio repõe os controlos desativados a meio de uma operação", () => {
    const at = client.indexOf("replaceController?.abort?.()");
    assert.ok(at > 0);
    const reset = client.slice(at, at + 700);
    for (const c of ["documentReplace", "documentEdit", "documentDownload", "newButton"])
        assert.match(reset, new RegExp(`e\\.${c}\\.disabled = false`), c);
    assert.match(reset, /replacingDocument = false/);
});

test("withReplacedContent recusa um carimbo que não seja um inteiro seguro", () => {
    const file = { name: "a", type: "text/plain" };
    for (const bad of ["2026-10-29T10:00:00.000Z", 1.5, NaN, undefined, null])
        assert.throws(() => withReplacedContent(original(), uploaded(), file, bad), /updatedUtc/);
});
