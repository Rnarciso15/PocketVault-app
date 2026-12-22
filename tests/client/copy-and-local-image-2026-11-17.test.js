// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";

const read = path => readFile(new URL(path, import.meta.url), "utf8");
const razor = () => read("../../src/PocketVault.Web/Components/Pages/Vault.razor");

test("/criar-conta renderiza no servidor «Cria a tua conta» quando o registo está aberto", async () => {
    const markup = await razor();
    const title = /<h1[^>]*data-vault-signin-title[^>]*>[\s\S]*?<\/h1>/.exec(markup)?.[0] ?? "";
    assert.match(title, /AcademicRegistrationEnabled/);
    assert.match(title, /Cria a tua conta/);
    assert.match(title, /Entrar no PocketVault/);
    const lead = /<p[^>]*data-vault-signin-lead[^>]*>[\s\S]*?<\/p>/.exec(markup)?.[0] ?? "";
    assert.match(lead, /AcademicRegistrationEnabled/);
    assert.match(lead, /Cada pessoa fica com a sua conta e o seu cofre pessoal/);
    assert.doesNotMatch(lead, /plano/i);
});

test("no cofre local sem conta as imagens ficam desativadas e explicadas (pela página, sem reescrever o nome no editor)", async () => {
    const page = await read("../../src/PocketVault.Web/Client/security/vault-page.js");
    const markup = await razor();
    assert.match(page, /imageStore: localMode \? null/);
    assert.match(page, /LOCAL_IMAGES_UNAVAILABLE = "As imagens nas notas precisam do cofre Web com conta/);
    assert.match(page, /imageButton\.setAttribute\("aria-describedby"|setAttribute\("aria-describedby", imageHelp\.id\)/);
    assert.match(markup, /id="vault-note-image-unavailable"[^>]*data-vault-note-image-unavailable/);
});

test("o desbloqueio do cofre local não diz «A tua sessão está pronta» nem «Conta autenticada»", async () => {
    const markup = await razor();
    const unlock = markup.slice(markup.indexOf("data-vault-locked"));
    const aside = /<aside class="pv-unlock__intro"[\s\S]*?<\/aside>/.exec(unlock)?.[0] ?? "";
    const localIdx = aside.indexOf("IsLocalRoute");
    assert.ok(localIdx >= 0, "o texto depende da rota local");
    assert.match(aside, /Cofre local/);
    assert.ok(aside.indexOf("Sessão pronta") > localIdx, "o texto da conta só no ramo da conta");
    assert.ok(aside.indexOf("Conta autenticada") > localIdx, "«Conta autenticada» só no ramo da conta");
});
