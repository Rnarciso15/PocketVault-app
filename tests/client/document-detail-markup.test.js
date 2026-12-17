// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const client = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");

const documentArticle = razor.slice(razor.indexOf("data-vault-document hidden"), razor.indexOf("data-vault-document-feedback"));

test("o detalhe do documento tem os controlos de edição com nome acessível", () => {
    for (const attr of ["data-vault-document-edit", "data-vault-document-edit-save", "data-vault-document-edit-cancel"])
        assert.match(documentArticle, new RegExp(`<button[^>]*${attr}(?![-\w])[^>]*aria-label="[^"]+"`), attr);
    assert.match(documentArticle, /data-vault-document-edit[^>]*aria-label="Editar nome e descrição"/);
    assert.match(documentArticle, /data-vault-document-edit-save[^>]*aria-label="Guardar"[^>]*aria-keyshortcuts="Control\+S"[^>]*title="Guardar \(Ctrl\+S\)"/);
    assert.match(documentArticle, /data-vault-document-edit-cancel[^>]*aria-label="Descartar"/);
    assert.match(documentArticle, /data-pv-icon="pencil"/);
    assert.match(documentArticle, /data-pv-icon="save"/);
    assert.match(documentArticle, /data-pv-icon="undo"/);
});

test("os campos de edição têm rótulo, limite e a descrição é uma textarea", () => {
    assert.match(documentArticle, /<label[^>]*for="vault-document-name-input"/);
    assert.match(documentArticle, /<input[^>]*id="vault-document-name-input"[^>]*data-vault-document-name-input[^>]*maxlength="260"|<input[^>]*data-vault-document-name-input[^>]*maxlength="260"/);
    assert.match(documentArticle, /<label[^>]*for="vault-document-description-input"/);
    assert.match(documentArticle, /<textarea[^>]*data-vault-document-description-input/);
    assert.match(documentArticle, /data-vault-document-edit-conflict/);
    assert.match(documentArticle, /Manter as minhas alterações/);
    assert.match(documentArticle, /Usar a versão do servidor/);
});

test("o comentário já não diz que editar não existe", () => {
    assert.doesNotMatch(razor, /Não há\s+"editar" ainda/);
    assert.doesNotMatch(client, /is not here yet: today the only edit is deleting/);
});

test("a gravação usa as chamadas reais e trata o conflito 409", () => {
    const save = client.slice(client.indexOf("async function submitDocumentEdit"), client.indexOf("async function resolveDocumentConflict"));
    assert.match(save, /withEditedMetadata\(/);
    assert.doesNotMatch(save.slice(0, save.indexOf("documentsClient.update(")), /findCurrentRecord\(/);
    assert.match(save, /session\.encryptDocumentMetadata\(/);
    assert.match(save, /documentsClient\.update\(vaultIdentifier, known\.recordId, known\.revision, envelope\)/);
    assert.match(save, /VaultRecordConflictError/);
    assert.match(save, /sessionLost\(error\)/);
    assert.match(save, /g !== generation \|\| state !== "unlocked"/);
    assert.match(save, /completeEditSave\(edited, "Documento atualizado\.", snapshot\)/);
    const finish = client.slice(client.indexOf("function finishDocumentEdit"), client.indexOf("async function submitDocumentEdit"));
    assert.match(finish, /byFileName\(/);
    assert.match(finish, /noticeDocument\(message, true\)/);
    const resolve = client.slice(client.indexOf("async function resolveDocumentConflict"), client.indexOf("async function deleteDocument"));
    assert.match(resolve, /documentsClient\.update\(/);
    assert.match(resolve, /session\.decryptDocumentMetadata\(/);
});

test("atalhos: F2, Ctrl+S, Esc e Enter; sem fugas de conteúdo", () => {
    assert.match(client, /event\.key === "F2"/);
    assert.match(client, /mode === "edit-document"/);
    assert.match(client, /void submitDocumentEdit\(\)/);
    assert.match(client, /cancelDocumentEdit\(\)/);
    assert.match(client, /e\.documentNameInput\.addEventListener\("keydown"/);
    assert.match(client, /motion\.enter\(e\.documentEditForm\)/);
    assert.doesNotMatch(client, /console\.\w+\(.*(fileName|description)/);
});

test("limite e caracteres de caminho: mensagem, constante partilhada e F2 sem escrever", () => {
    assert.match(client, /não pode conter \/ \\\\ ou :/);
    assert.match(client, /name\.length > MAX_DOCUMENT_FILE_NAME \? name\.slice\(0, MAX_DOCUMENT_FILE_NAME\)/);
    assert.match(client, /event\.key === "F2" && !typing/);
});
