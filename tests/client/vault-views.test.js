// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Endereços das vistas do cofre e as vistas Perfil/Definições: menu sempre presente, sem dados do cofre no endereço.
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { formatRoute, parseRoute } from "../../src/PocketVault.Web/Client/ui/vault-routes.js";

const read = path => readFile(new URL(`../../src/PocketVault.Web/${path}`, import.meta.url), "utf8");

test("cada vista tem um endereço que volta à mesma vista", () => {
    for (const nav of ["entries", "favorites", "folders", "notes", "documents"])
        assert.deepEqual(parseRoute(formatRoute({ nav, panel: null })), { nav });
    assert.deepEqual(parseRoute("#perfil"), { panel: "profile", tab: "profile" });
    for (const tab of ["security", "sessions", "general"])
        assert.deepEqual(parseRoute(formatRoute({ panel: "settings", tab })), { panel: "settings", tab });
});

test("fragmentos que não são vistas ficam intocados", () => {
    for (const hash of ["", "#", "#primeiros-passos", "#verify=abc", "#external=linked", "#definicoes/x", "#notas/123", "#constructor", "#definicoes/toString"])
        assert.equal(parseRoute(hash), null, hash);
});

test("Perfil e Definições vivem no cofre, nascem de um template e não existem no cofre local nem na demonstração", async () => {
    const vault = await read("Components/Pages/Vault.razor");
    assert.match(vault, /@if \(!IsLocalRoute && !IsDemoRoute\)\s*\{\s*<section class="pv-view" data-vault-screen hidden/);
    assert.match(vault, /<template data-vault-screen-template>[\s\S]*AccountPanels \/>[\s\S]*<\/template>/);
    assert.match(vault, /data-vault-panel-open="profile"/);
    assert.match(vault, /data-vault-panel-open="settings"/);
    assert.match(vault, /href="\/account#conta"/);
});

test("fechar a vista descarta a página da conta e apaga o conteúdo; o bloqueio fecha-a", async () => {
    const views = await read("Client/ui/vault-views.js");
    assert.match(views, /function unmount\(\) \{\s*account\?\.dispose\(\);\s*account = null;\s*generator\?\.dispose\(\);\s*generator = null;\s*transfer\?\.dispose\(\);\s*transfer = null;\s*host\.replaceChildren\(\);/);
    assert.match(views, /function close\(\) \{\s*unmount\(\);/);
    const page = await read("Client/security/vault-page.js");
    assert.match(page, /autoLock\.disarm\(\);\s*closePanel\(\);\s*views\?\.clearIdentity\(\);/);
});

test("/account só salta para o cofre sem fragmento ou com #settings", async () => {
    const entry = await read("Client/entries/account.js");
    assert.match(entry, /\["", "#settings"\]\.includes\(location\.hash\)/);
    assert.match(entry, /location\.replace\("\/vault#definicoes"\)/);
});

test("as rotas do cofre não carregam o Blazor: o «Voltar» não pode repor o HTML do servidor por cima do cofre aberto", async () => {
    const app = await read("Components/App.razor");
    assert.match(app, /@if \(!Administrative && !VaultApp\)\s*\{\s*<script src="@Assets\["_framework\/blazor\.web\.js"\]">/);
    for (const route of ["/vault", "/entrar", "/criar-conta", "/vault-local"]) assert.ok(app.includes(`"${route}"`), route);
});

test("o Gerador tem endereço próprio e a password gerada sai da página com a vista", async () => {
    const { parseRoute, formatRoute } = await import("../../src/PocketVault.Web/Client/ui/vault-routes.js");
    assert.deepEqual(parseRoute("#gerador"), { panel: "generator", tab: "generator" });
    assert.equal(formatRoute({ panel: "generator" }), "#gerador");
    const view = await read("Client/ui/generator-view.js");
    assert.match(view, /dispose\(\) \{ value = ""; output\.textContent = ""; card\.remove\(\); \}/);
    assert.doesNotMatch(view, /localStorage|sessionStorage|writeText|Math\.random|console\./);
});

test("Importar e exportar tem endereço próprio e nada do CSV fica depois de sair da vista", async () => {
    const { parseRoute, formatRoute } = await import("../../src/PocketVault.Web/Client/ui/vault-routes.js");
    assert.deepEqual(parseRoute("#importar"), { panel: "transfer", tab: "transfer" });
    assert.equal(formatRoute({ panel: "transfer" }), "#importar");
    const view = await read("Client/ui/transfer-view.js");
    assert.match(view, /dispose\(\) \{ alive = false; clear\(\); input\.value = "";/);
    assert.doesNotMatch(view, /localStorage|sessionStorage|fetch\(|console\./);
});
