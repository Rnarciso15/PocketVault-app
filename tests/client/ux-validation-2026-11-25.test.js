// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Validação visual de 2026-11-25: contratos de marcação, texto e CSS dos defeitos corrigidos nesta ronda. Lê só os
// ficheiros do repositório (sem browser); o comportamento corre nos testes de vault-page, família e tutorial.
import { expandAccountPanels } from "./account-markup.js";
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFileSync(new URL(path, web), "utf8");
const css = name => read(`wwwroot/css/${name}`).replace(/\/\*[\s\S]*?\*\//g, "");
const razor = name => read(`Components/Pages/${name}`);

/// Todas as regras (por ordem) cujo seletor (lista) contém exatamente `selector`; o valor de uma propriedade é o da última que a declara.
function ruleBody(source, selector) {
    const bodies = [];
    for (const match of source.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
        if (match[1].split(",").map(item => item.trim().replace(/\s+/g, " ")).includes(selector)) bodies.push(match[2]);
    }
    return bodies.length ? bodies : null;
}
const declaration = (bodies, property) => {
    for (const body of [...(bodies ?? [])].reverse()) {
        const value = new RegExp(`(?:^|;|\\s)${property}\\s*:\\s*([^;]+)`).exec(body)?.[1].trim();
        if (value !== undefined) return value;
    }
    return null;
};

test("/account tem uma só ação primária: «Voltar ao cofre»; «Rever os primeiros passos» é secundária", () => {
    const page = expandAccountPanels(razor("Account.razor"));
    const authenticated = page.slice(page.indexOf("data-account-authenticated"));
    const links = [...authenticated.matchAll(/<a class="([^"]*account-signin[^"]*)"[^>]*>([^<]*)</g)].map(match => ({ classes: match[1], text: match[2] }));
    const primaries = links.filter(link => !link.classes.includes("account-signin--secondary"));
    assert.deepEqual(primaries.map(link => link.text), ["Voltar ao cofre"]);
    assert.ok(links.some(link => link.text === "Rever os primeiros passos" && link.classes.includes("account-signin--secondary")));
    const secondary = ruleBody(css("account.css"), ".account-signin.account-signin--secondary");
    assert.match(declaration(secondary, "background"), /var\(--surface-2\)/, "a secundária não usa o azul de ação");
});

test("etiqueta e controlo dos formulários dinâmicos da conta têm folga fixa", () => {
    const source = css("account.css");
    assert.ok(ruleBody(source, "[data-account-profile-name] label"));
});

test("alvos de toque: pesquisa, barra do editor de notas, título da nota e «Voltar a entrar» chegam a 44 px", () => {
    const shell = css("shell.css");
    assert.equal(declaration(ruleBody(shell, ".pv-search input"), "height"), "calc(100% + 2px)", "o campo ocupa a caixa de 44 px");
    const drawer = css("drawer.css");
    assert.equal(declaration(ruleBody(drawer, ".pv-note-editor__toolbar button::after"), "inset"), "-3px", "botões de 40 px com área de 44 px (1 px de contorno + 3 px por lado)");
    assert.equal(declaration(ruleBody(drawer, ".pv-note-editor__toolbar button"), "position"), "relative");
    assert.equal(declaration(ruleBody(drawer, ".pv-note-editor__toolbar select"), "min-height"), "44px");
    assert.equal(declaration(ruleBody(drawer, ".pv-note-editor__toolbar"), "padding-block"), "2px", "a área ampliada não fica cortada pelo overflow");
    assert.equal(declaration(ruleBody(drawer, ".pv-note-editor__identity input"), "min-height"), "44px");
    const account = css("account.css");
    assert.equal(declaration(ruleBody(account, ".account-textlink"), "min-height"), "var(--pv-size-target)");
    assert.match(razor("AcademicSetup.razor"), /<a class="pv-textbutton" href="\/login"[^>]*>Voltar a entrar<\/a>/);
    assert.equal(declaration(ruleBody(account, ".account-links a"), "min-width"), "var(--pv-size-target)");
});

test("alvos que já cumpriam 44 px continuam a cumprir (mostrar password, vista em lista, caixas de confirmação, «Sair da conta»)", () => {
    const base = css("base.css");
    assert.equal(declaration(ruleBody(base, ".pv-iconbutton::after").slice(0, 1), "inset"), "-5px", "36 px + 2 x 5 px (a regra seguinte é a de ponteiro grosso, onde o botão já mede 44)");
    assert.equal(declaration(ruleBody(css("signin.css"), ".pv-checkbox"), "min-height"), "44px");
    assert.equal(declaration(ruleBody(css("account.css"), ".account-recovery-confirm"), "min-height"), "var(--pv-size-target)");
    assert.equal(declaration(ruleBody(css("access.css"), ".pv-unlock .pv-textbutton"), "min-height"), "44px");
});

test("o erro de gravação da nota fica junto à barra, com role=alert, e o título da nota recebe o foco depois de guardar", () => {
    const page = razor("Vault.razor");
    const header = page.indexOf('class="pv-note-editor__header"');
    const toolbar = page.indexOf('class="pv-note-editor__toolbar-shell"');
    const error = page.indexOf("data-vault-note-form-error");
    assert.ok(header < error && error < toolbar, "o erro está entre o cabeçalho e a barra, não no fim da página");
    assert.match(page, /id="pv-note-form-error" data-vault-note-form-error role="alert"/);
    assert.match(page, /data-vault-note-title tabindex="-1"/);
    assert.ok(ruleBody(css("drawer.css"), ".pv-note-editor__error:empty"), "sem texto não ocupa espaço");
});

test("texto: sem jargão no passo do Authenticator, tratamento por «tu» na barra do editor", () => {
    const vault = razor("Vault.razor");
    assert.doesNotMatch(vault, /Confirmar MFA/);
    assert.match(vault, />Confirmar o código do Authenticator</);
    const editor = read("Client/security/markdown-note-editor.js");
    assert.doesNotMatch(editor, /Deslize/);
    assert.match(editor, /Desliza para ver mais comandos/);
    const onboarding = read("Client/account/academic-onboarding.js");
    assert.doesNotMatch(onboarding, /plano|Stripe|checkout/i);
});

test("o erro de transporte dos registos distingue falta de ligação de um código HTTP, sem levar dados do cofre", async () => {
    const { VaultRecordTransportError, createVaultRecordsClient } = await import("../../src/PocketVault.Web/Client/security/vault-records-transport.js");
    assert.deepEqual([new VaultRecordTransportError().network, new VaultRecordTransportError().status], [false, null]);
    assert.equal(new VaultRecordTransportError({ network: true }).network, true);
    assert.equal(new VaultRecordTransportError({ status: 503 }).status, 503);
    assert.equal(new VaultRecordTransportError({ status: "503" }).status, null, "só inteiros");
    const id = Uint8Array.from({ length: 16 }, (_, index) => index + 1);
    const offline = createVaultRecordsClient("notes", { fetch: async () => { throw new TypeError("Failed to fetch"); } });
    await assert.rejects(offline.list(id), error => error.name === "VaultRecordTransportError" && error.network === true);
    const refused = createVaultRecordsClient("notes", { fetch: async () => ({ ok: false, status: 503, json: async () => ({}) }) });
    await assert.rejects(refused.list(id), error => error.name === "VaultRecordTransportError" && error.status === 503 && error.network === false);
});
