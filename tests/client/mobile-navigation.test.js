// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const shellCss = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/shell.css", import.meta.url), "utf8");
const drawerCss = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/drawer.css", import.meta.url), "utf8");

test("short-landscape rail distributes destinations within the available width", () => {
    assert.match(shellCss, /\.pv-rail__group\s*\{[^}]*flex:\s*5\s+1\s+0/);
    assert.match(shellCss, /\.pv-rail__group--end\s*\{[^}]*flex:\s*3\s+1\s+0/);
    assert.match(shellCss, /\.pv-rail__item\s*\{[^}]*flex:\s*1\s+1\s+0[^}]*min-width:\s*0/);
});

test("labels collapse below 480px while the existing accessible names remain in the page", async () => {
    assert.match(shellCss, /@media\s*\(max-width:\s*480px\)[\s\S]*?\.pv-rail__label\s*\{\s*display:\s*none;/);

    const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    for (const label of ["Palavras-passe", "Favoritos", "Pastas", "Notas", "Documentos", "Conta e definições", "Ajuda", "Bloquear"])
        assert.ok(vault.includes(`aria-label="${label}"`), `Missing accessible navigation name: ${label}`);
});

test("mobile navigation has labelled primary destinations, more and lateral safe areas", async () => {
    const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    for (const name of ["entries", "favorites", "folders", "notes", "documents"])
        assert.match(vault, new RegExp(`data-vault-mobile-nav="${name}"`));
    assert.match(vault, /<summary><span data-pv-icon="more" aria-hidden="true"><\/span><span class="pv-mobile-nav__label">Mais<\/span><\/summary>/);
    assert.match(shellCss, /\.pv-mobile-nav\s*\{[^}]*safe-area-inset-left[^}]*safe-area-inset-right/);
});

test("short landscape viewports use the bottom rail and a full-screen drawer", () => {
    const landscape = String.raw`\(max-width:\s*1100px\)\s+and\s+\(max-height:\s*480px\)\s+and\s+\(orientation:\s*landscape\)`;
    assert.match(shellCss, new RegExp(`@media\\s*${landscape}[\\s\\S]*?\\.pv-app\\s*\\{[\\s\\S]*?grid-template-rows:\\s*minmax\\(0,\\s*1fr\\)\\s+auto`));
    assert.match(shellCss, new RegExp(`@media\\s*${landscape}[\\s\\S]*?\\.pv-rail\\s*\\{[\\s\\S]*?grid-row:\\s*2`));
    assert.match(drawerCss, new RegExp(`@media\\s*${landscape}[\\s\\S]*?\\.pv-drawer\\s*\\{[\\s\\S]*?inset:\\s*0`));
});

test("landscape labels appear only above the narrow-width breakpoint", () => {
    const narrowLabels = shellCss.match(/@media\s*\(max-width:\s*480px\)[^{]*\{[\s\S]*?\.pv-rail__label\s*\{[^}]*display:\s*none/);
    const wideLandscapeLabels = shellCss.match(/@media\s*\(min-width:\s*481px\)[^{]*orientation:\s*landscape[^{]*\{[\s\S]*?\.pv-rail__label\s*\{[^}]*display:\s*block/);

    assert.ok(narrowLabels, "narrow widths keep visual labels hidden");
    assert.ok(wideLandscapeLabels, "landscape labels require enough width");
});

test("bottom rail and fullscreen drawer clear lateral safe areas", async () => {
    const app = await readFile(new URL("../../src/PocketVault.Web/Components/App.razor", import.meta.url), "utf8");
    assert.match(app, /viewport-fit=cover/);

    const railSafeArea = shellCss.match(/@media\s*\(max-width:\s*720px\)\s*,\s*\(max-width:\s*1100px\)\s+and\s+\(max-height:\s*480px\)\s+and\s+\(orientation:\s*landscape\)\s*\{([\s\S]*?)\n\}/);
    assert.ok(railSafeArea, "mobile and short-landscape rail share safe-area handling");
    assert.match(railSafeArea[1], /\.pv-rail\s*\{[^}]*padding-left:\s*calc\(var\(--space-2\)\s*\+\s*env\(safe-area-inset-left\)\)/);
    assert.match(railSafeArea[1], /\.pv-rail\s*\{[^}]*padding-right:\s*calc\(var\(--space-2\)\s*\+\s*env\(safe-area-inset-right\)\)/);

    const drawerSafeArea = drawerCss.match(/@media\s*\(max-width:\s*720px\)\s*,\s*\(max-width:\s*1100px\)\s+and\s+\(max-height:\s*480px\)\s+and\s+\(orientation:\s*landscape\)\s*\{([\s\S]*?)\n\}/);
    assert.ok(drawerSafeArea, "fullscreen drawer states share safe-area handling");
    assert.match(drawerSafeArea[1], /\.pv-drawer\s*\{[^}]*padding-left:\s*env\(safe-area-inset-left\)/);
    assert.match(drawerSafeArea[1], /\.pv-drawer\s*\{[^}]*padding-right:\s*env\(safe-area-inset-right\)/);
});

test("a barra inferior mostra ícones da barra lateral com rótulo visível, alvo mínimo e separador ativo reforçado", async () => {
    const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    const nav = vault.slice(vault.indexOf('<nav class="pv-mobile-nav"'), vault.indexOf("</nav>", vault.indexOf('<nav class="pv-mobile-nav"')));
    // Mesmos ícones da barra lateral: grid (Palavras-passe), star (Favoritos) e more (Mais), com o rótulo em texto.
    assert.match(nav, /data-vault-mobile-nav="entries"><span data-pv-icon="key" aria-hidden="true"><\/span><span class="pv-mobile-nav__label">Palavras-passe<\/span>/);
    assert.match(nav, /data-vault-mobile-nav="favorites"><span data-pv-icon="star" aria-hidden="true"><\/span><span class="pv-mobile-nav__label">Favoritos<\/span>/);
    assert.match(nav, /<summary><span data-pv-icon="more" aria-hidden="true"><\/span><span class="pv-mobile-nav__label">Mais<\/span><\/summary>/);
    assert.match(vault, /data-vault-nav="entries"[^>]*><span data-pv-icon="key"/);
    assert.match(shellCss, /min-height:\s*56px/);
    assert.match(shellCss, /\.pv-mobile-nav > \[aria-current="page"\]::before/);
    assert.match(shellCss, /\.pv-mobile-nav \[aria-current="page"\]\s*\{[^}]*font-weight:\s*600/);
    assert.ok(!/style=|<script/.test(nav), "sem estilos nem scripts inline (CSP)");
});

test("o bloqueio vive na navegação (barra lateral e menu Mais), sem botão no cabeçalho nem cartão do cofre", async () => {
    const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    assert.ok(!vault.includes("pv-workspace-card"), "sem cartão «Cofre pessoal»");
    assert.ok(!vault.includes("pv-workspace-lock"), "sem botão Bloquear no cabeçalho");
    assert.match(vault, /data-vault-lock[^>]*><span data-pv-icon="lock"/);
    const menu = vault.slice(vault.indexOf('<div class="pv-mobile-menu">'), vault.indexOf("</details>", vault.indexOf('<div class="pv-mobile-menu">')));
    assert.match(menu, /data-vault-mobile-lock[^>]*><span data-pv-icon="lock" aria-hidden="true"><\/span>Bloquear<\/button>/);
});

test("opções e definições usam o interruptor partilhado; consentimentos ficam com a caixa clássica", async () => {
    const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    const base = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/base.css", import.meta.url), "utf8");
    const tokens = await readFile(new URL("../../src/PocketVault.Web/wwwroot/tokens.css", import.meta.url), "utf8");
    for (const hook of ["data-vault-note-find-case", "data-vault-note-find-word"])
        assert.match(vault, new RegExp(`<input type="checkbox" role="switch" ${hook} />`), hook);
    for (const hook of ["data-vault-register-age-declaration", "data-vault-loss-ack"])
        assert.ok(!new RegExp(`role="switch"[^>]*${hook}`).test(vault), `${hook} fica caixa clássica`);
    assert.match(base, /\.pv-switch\s*\{[^}]*min-height:\s*44px/);
    assert.match(base, /\.pv-switch__track::after\s*\{[^}]*transition:\s*transform var\(--motion-switch\) var\(--motion-ease-switch\)/);
    assert.match(base, /\.pv-switch > input:checked \+ \.pv-switch__track::after\s*\{\s*transform:/);
    assert.match(tokens, /--motion-switch:\s*var\(--pv-motion-duration-attention\)/);
    assert.match(tokens, /prefers-reduced-motion[\s\S]*--motion-switch:\s*0ms/);
});

test("o favorito é uma estrela interativa com aria-pressed, alvo mínimo e transição só opacity/transform", async () => {
    const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    const base = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/base.css", import.meta.url), "utf8");
    assert.match(vault, /<button type="button" class="pv-star-toggle" data-vault-entry-form-favorite aria-pressed="false">/);
    assert.ok(!/role="switch" data-vault-entry-form-favorite/.test(vault), "o favorito já não é interruptor");
    assert.match(base, /\.pv-star-toggle\s*\{[^}]*min-height:\s*44px/);
    assert.match(base, /\.pv-star-toggle__filled\s*\{[^}]*transition:\s*opacity var\(--motion-switch\)[^;]*,\s*transform var\(--motion-switch\)/);
    assert.match(base, /\.pv-star-toggle\[aria-pressed="true"\] \.pv-star-toggle__filled\s*\{[^}]*opacity:\s*1/);
});

test("o menu Mais mostra um ícone da barra lateral em cada item", async () => {
    const vault = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    const menu = vault.slice(vault.indexOf('<div class="pv-mobile-menu">'), vault.indexOf("</details>", vault.indexOf('<div class="pv-mobile-menu">')));
    for (const [icon, label] of [["folder", "Pastas"], ["note", "Notas"], ["document", "Documentos"], ["account", "Conta e definições"], ["check", "Primeiros passos"], ["help", "Ajuda"], ["chat", "Avaliar o PocketVault"], ["lock", "Bloquear"]])
        assert.match(menu, new RegExp(`<span data-pv-icon="${icon}" aria-hidden="true"></span>${label}<`), label);
});

test("botões, itens de navegação e linhas têm estado premido imediato sem movimento", async () => {
    const base = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/base.css", import.meta.url), "utf8");
    for (const selector of [".pv-iconbutton:active", ".pv-star-toggle:active", ".pv-rail__item:active", ".pv-tile:active", ".pv-mobile-nav :is(button, summary, a):active"])
        assert.ok(base.includes(selector), selector);
});
