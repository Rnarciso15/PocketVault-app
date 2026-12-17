// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createI18n, localizeHtml } from "./helpers/i18n.mjs";
// Regressões da auditoria de acessibilidade de 2026-11-10 (docs/accessibility-audit-2026-11-10.md): análise estática.
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const html = localizeHtml(await readFile(path.join(root, "src/popup/index.html"), "utf8")).replace(/\r\n/g, "\n");
const script = (await readFile(path.join(root, "src/popup/index.js"), "utf8")).replace(/\r\n/g, "\n");

test("a faixa de estado é um grupo com nome (aria-label num div sem papel é ignorado)", () => {
    assert.match(html, /<div class="status-strip visually-hidden" role="group" aria-label="Estado da conta e do cofre">/);
});

test("as duas secções de credenciais têm nomes diferentes (landmark-unique)", () => {
    assert.match(html, /<section id="view-credentials" class="view" aria-label="Passwords">/);
    assert.match(html, /<section id="vault-unlocked-view" class="credentials-view" aria-labelledby="credentials-heading" hidden>/);
});

test("o botão de mostrar a password mantém o nome e muda só aria-pressed", () => {
    assert.doesNotMatch(script, /Ocultar a password principal|"Ocultar" : "Mostrar"/);
    assert.match(script, /const label = t\("showMasterPassword"\);/);
    assert.match(script, /passwordReveal\.setAttribute\("aria-pressed", String\(showing\)\)/);
});

test("a caixa de confirmação de subdomínio tem um nome que contém o texto visível (WCAG 2.5.3)", () => {
    assert.match(script, /scopeLabel\.textContent = t\("confirmFill", result\.pageHost\)/);
    assert.match(script, /consent\.setAttribute\("aria-label", t\("confirmFillAria", result\.pageHost, /);
    // O nome acessível começa pelo texto visível em cada idioma (WCAG 2.5.3).
    for (const locale of ["pt_PT", "en"]) {
        const i18n = createI18n(locale);
        const visible = i18n.getMessage("confirmFill", ["exemplo.test"]);
        assert.ok(i18n.getMessage("confirmFillAria", ["exemplo.test", "Nome", "outro.test"]).startsWith(visible), `${locale}: o nome acessível tem de começar pelo texto visível`);
    }
});

// ---- Resíduos do design system (2026-11-11): alto contraste do Windows e hover dos campos no popup ----
const css = (await readFile(path.join(root, "src/popup/popup.css"), "utf8")).replace(/\r\n/g, "\n");
const forcedColors = /@media \(forced-colors: active\) \{\n([\s\S]*?)\n\}\n/.exec(css)?.[1] ?? "";

test("alto contraste: existe um bloco forced-colors com foco e estados em cores do sistema (achado 28 da auditoria)", () => {
    assert.ok(forcedColors, "falta @media (forced-colors: active) em popup.css");
    assert.match(forcedColors, /:focus-visible \{[^}]*outline: 3px solid Highlight;/);
    assert.match(forcedColors, /\.nav-button\[aria-current="page"\][^{]*\{[^}]*outline: 2px solid Highlight;/);
    assert.match(forcedColors, /\.button \{[^}]*border-color: ButtonText;/);
    assert.match(forcedColors, /:disabled[^{]*\{[^}]*color: GrayText;/);
    assert.match(forcedColors, /\.status-dot \{[^}]*forced-color-adjust: none;[^}]*background: CanvasText;/);
});

test("alto contraste: só palavras-chave do sistema (nada de cores literais nem de tokens) e sem estilos em linha", () => {
    assert.ok(forcedColors, "falta o bloco forced-colors");
    assert.doesNotMatch(forcedColors, /#[0-9a-f]{3,8}\b|rgb\(|var\(--/i);
    assert.doesNotMatch(html, /\sstyle=/);
    assert.doesNotMatch(css, /unsafe-inline|@import|url\(\s*["']?https?:/);
});

test("campos: o hover aclara o contorno com o token do design system, sem pisar o foco", () => {
    const rule = /select:hover[^{]*\{[^}]*\}/.exec(css)?.[0] ?? "";
    assert.match(rule, /:not\(:disabled\)/);
    assert.match(rule, /:not\(:focus\)/);
    assert.match(rule, /border-color: var\(--pv-color-border-hover\);/);
});

// ---- Fatia S6 (2026-11-13): estado ocupado, passo de desbloqueio junto e áreas de clique ----
test("estado ocupado: região viva com texto, spinner decorativo e sem nome duplicado", () => {
    assert.match(html, /<p id="unlock-progress" class="inline-status" role="status" hidden>\s*<span class="spinner" aria-hidden="true"><\/span>\s*<span id="unlock-progress-text">[^<]+<\/span>\s*<\/p>/);
    assert.match(script, /setAttribute\("aria-busy", "true"\)/);
    assert.match(script, /setAttribute\("aria-busy", "false"\)/);
});

test("alto contraste: o spinner mantém-se visível com cores do sistema", () => {
    assert.match(forcedColors, /\.spinner \{[^}]*border-color: GrayText;[^}]*border-top-color: Highlight;/);
});

test("a área de clique ampliada é um pseudo-elemento vazio que não esconde o foco nem altera o nome acessível", () => {
    for (const selector of [".icon-button", ".button-small", ".text-button"]) {
        const escaped = selector.replace(".", "\\.");
        const pseudo = new RegExp(`${escaped}::after \\{([^}]*)\\}`).exec(css)?.[1] ?? "";
        assert.match(pseudo, /content: "";/, selector);
        assert.doesNotMatch(pseudo, /pointer-events:\s*none|background|border|outline|opacity/, selector);
    }
    assert.match(css, /:focus-visible \{ outline: 3px solid var\(--pv-color-focus-ring\); outline-offset: 2px; \}/);
    assert.doesNotMatch(html, /settings-shortcut/, "um só acesso às definições: a navegação inferior");
});

test("com um só cofre o passo de preparação é automático; o botão fica como recurso e o foco vai para a password", () => {
    assert.match(html, /<button id="prepare" class="button button-primary" type="button" disabled hidden>Preparar desbloqueio<\/button>/);
    assert.match(script, /passwordInput\.focus\(\)/);
    assert.match(script, /prepare\.hidden = /);
});
