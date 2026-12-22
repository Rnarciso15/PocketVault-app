// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile, readdir } from "node:fs/promises";
import test from "node:test";
import { ICON_NAMES } from "../../src/PocketVault.Web/Client/ui/icons.js";

const root = new URL("../../src/PocketVault.Web/", import.meta.url);
const razor = await readFile(new URL("Components/Pages/Vault.razor", root), "utf8");
const drawer = await readFile(new URL("wwwroot/css/drawer.css", root), "utf8");
const tokens = await readFile(new URL("wwwroot/tokens.css", root), "utf8");
const vaultPage = await readFile(new URL("Client/security/vault-page.js", root), "utf8");

/// O elemento <button> que contém o atributo dado (marcação em linha única, como no resto do ficheiro).
function buttonWith(attribute) {
    const line = razor.split("\n").find((l) => l.includes(`<button`) && l.includes(attribute));
    assert.ok(line, `botão com ${attribute} em falta`);
    return line;
}

test("every data-pv-icon in Vault.razor names an existing icon", () => {
    const names = [...razor.matchAll(/data-pv-icon="([^"]+)"/g)].map((m) => m[1]);
    assert.ok(names.length > 20);
    for (const name of names) assert.ok(ICON_NAMES.includes(name), `ícone inexistente: ${name}`);
});

test("form save buttons carry the save icon and the visible label", () => {
    for (const attribute of ["data-vault-note-form-save", "data-vault-entry-form-save"]) {
        const line = buttonWith(attribute);
        assert.match(line, /data-pv-icon="save"/);
        assert.match(line, />Guardar</);
        assert.match(line, /title="Guardar/);
    }
});

test("Ctrl+S is advertised only on the buttons that really respond to it", () => {
    const withShortcut = razor.split("\n").filter((l) => l.includes("<button") && /title="[^"]*Ctrl\+S(?!hift)/.test(l));
    const names = withShortcut.map((l) => l.match(/data-vault-[\w-]+-save\b/)?.[0]);
    assert.deepEqual(names.sort(), ["data-vault-document-edit-save", "data-vault-note-form-save"]);
    assert.match(buttonWith("data-vault-entry-form-save"), /title="Guardar"/);
});

test("download uses the download icon with an accessible name and a title", () => {
    const line = buttonWith("data-vault-document-download");
    assert.match(line, /data-pv-icon="download"/);
    assert.match(line, /aria-label="Descarregar"/);
    assert.match(line, /title="Descarregar"/);
});

test("note edit uses the pencil icon", () => {
    assert.match(buttonWith("data-vault-note-edit"), /data-pv-icon="pencil"/);
});

test("every icon-only button has both aria-label and title", () => {
    const lines = razor.split("\n").filter((l) => l.includes("<button") && /class="pv-iconbutton/.test(l));
    assert.ok(lines.length > 10);
    for (const line of lines) {
        assert.match(line, /aria-label="[^"]+"/, line.trim());
        assert.match(line, /title="[^"]+"/, line.trim());
    }
});

test("the unsaved state is not signalled by colour alone", () => {
    assert.match(drawer, /\.pv-note-editor__status\[data-dirty="true"\]::before\s*\{[^}]*content:\s*""[^}]*border-radius:\s*50%/);
});

test("the unsaved indicator is written by one setter only", () => {
    assert.match(vaultPage, /function setNoteDirty\(value\)/);
    const lines = vaultPage.split("\n");
    const setterStart = lines.findIndex((l) => l.includes("function setNoteDirty("));
    const outside = lines.filter((l, i) => i < setterStart || i > setterStart + 3);
    for (const l of outside) {
        assert.doesNotMatch(l, /dataset\.dirty\s*=/, l.trim());
        assert.doesNotMatch(l, /noteEditorStatus\.textContent\s*=\s*[^;]*(Por guardar|Sem alterações por guardar)/, l.trim());
    }
    for (const name of ["clearDrawer", "resetNoteForm", "fillNoteForm"]) {
        const start = vaultPage.indexOf(`function ${name}(`);
        assert.ok(start >= 0, name);
        const body = vaultPage.slice(start, vaultPage.indexOf("\n    }\n", start));
        assert.match(body, /setNoteDirty\(false\)/, name);
    }
    const clear = vaultPage.slice(vaultPage.indexOf("function clearDrawer("), vaultPage.indexOf("function resetNoteForm("));
    assert.match(clear, /documentName\.title\s*=\s*""/);
});

test("the document header keeps the close button on row 1 and wraps the actions to row 2", () => {
    const head = drawer.match(/\[data-vault-document\] \.pv-detail__head\s*\{([^}]*)\}/)?.[1] ?? "";
    assert.match(head, /flex-wrap:\s*wrap/);
    const identity = drawer.match(/\[data-vault-document\] \.pv-detail__identity\s*\{([^}]*)\}/)?.[1] ?? "";
    assert.match(identity, /min-width:\s*0/);
    // (b) uma só base para botões de 36 e de 44 px: ver o teste aritmético abaixo.
    assert.match(identity, /flex:\s*1 1 calc\(100% - 120px\)/);
    // (a) o fechar fica antes das ações (mesma primeira linha); as ações vêm depois.
    const close = drawer.match(/\[data-vault-document\] \.pv-detail__close\s*\{([^}]*)\}/)?.[1] ?? "";
    const actions = drawer.match(/\[data-vault-document\] \.pv-detail__head > \.pv-iconbutton:not\(\.pv-detail__close\)\s*\{([^}]*)\}/)?.[1] ?? "";
    const closeOrder = Number(close.match(/order:\s*(-?\d+)/)?.[1]);
    const actionsOrder = Number(actions.match(/order:\s*(-?\d+)/)?.[1]);
    assert.ok(closeOrder > 0 && closeOrder < actionsOrder, "fechar deve preceder as ações");
    assert.match(close, /margin-left:\s*auto/);
});

test("the narrow and landscape-short overrides of the document header are kept and scoped", () => {
    // (c) os dois blocos (≤720 px e paisagem baixa) repõem: voltar primeiro, ícone, identidade e ações sem ordem própria.
    const narrowIdentity = drawer.match(/\[data-vault-document\] \.pv-detail__identity \{ flex-basis: calc\(100% - 120px\); \}/g) ?? [];
    assert.equal(narrowIdentity.length, 2);
    const narrowClose = drawer.match(/\[data-vault-document\] \.pv-detail__close \{ order: -1; margin-left: 0; \}/g) ?? [];
    assert.equal(narrowClose.length, 2);
    const narrowActions = drawer.match(/\[data-vault-document\] \.pv-detail__head > \.pv-iconbutton:not\(\.pv-detail__close\) \{ order: 0; \}/g) ?? [];
    assert.equal(narrowActions.length, 2);
    // (d) nenhuma regra de cabeçalho/identidade que mexe em quebra ou base vaza para entradas e notas.
    const blocks = [...drawer.matchAll(/([^{}]+)\{([^{}]*)\}/g)].map((m) => ({ selector: m[1].trim(), body: m[2] }));
    const sensitive = blocks.filter((r) => /\.pv-detail__(head|identity)\b/.test(r.selector) && /flex-wrap|flex-basis|flex:\s*1 1 calc/.test(r.body));
    assert.ok(sensitive.length >= 4, "regras sensíveis em falta (teste vazio?)");
    for (const rule of sensitive) assert.match(rule.selector, /\[data-vault-document\]/, rule.selector);
});

test("a pressed toolbar button keeps 4.5:1 text contrast in dark theme", () => {
    const rule = drawer.match(/\.pv-note-editor__toolbar-shell :is\(button, select\)\[aria-pressed="true"\]\s*\{([^}]*)\}/)?.[1] ?? "";
    // --accent-text sobre --accent-subtle dá 4.26:1 no tema escuro.
    assert.doesNotMatch(rule, /color:\s*var\(--accent-text\)/);
    assert.match(rule, /color:\s*var\(--text-primary\)/);
});

test("the document name in the detail header can wrap and shows its full name as title", () => {
    const rule = drawer.match(/\.pv-detail__identity h2\[data-vault-document-name\]\s*\{([^}]*)\}/)?.[1] ?? "";
    assert.match(rule, /white-space:\s*normal/);
    assert.match(rule, /overflow-wrap:\s*anywhere/);
    assert.match(rule, /-webkit-line-clamp:\s*3/);
    assert.match(vaultPage, /e\.documentName\.title\s*=\s*document\.fileName/);
});

async function stylesheets() {
    const dir = new URL("wwwroot/css/", root);
    const files = (await readdir(dir)).filter((f) => f.endsWith(".css"));
    const all = [];
    for (const f of files) all.push([f, await readFile(new URL(f, dir), "utf8")]);
    all.push(["tokens.css", tokens]);
    assert.ok(files.length >= 5, "folhas de estilo em falta");
    return all;
}

// Duas folhas usam translate/scale individuais (motion-pack.css e site-footer.css, esta gerada de design-system/components/legal/legal.css
// para o diálogo legal). A isenção é só para o que está dentro de @media (prefers-reduced-motion: no-preference): os blocos são retirados
// e o resto da folha cumpre a mesma regra que todas as outras.
const individualTransformAllowed = new Set(["motion-pack.css", "site-footer.css"]);
function withoutNoPreference(css) {
    let result = css;
    for (let start; (start = result.indexOf("@media (prefers-reduced-motion: no-preference)")) >= 0;) {
        let depth = 0, end = result.indexOf("{", start);
        for (; end < result.length; end++) {
            if (result[end] === "{") depth++;
            else if (result[end] === "}" && --depth === 0) break;
        }
        assert.equal(depth, 0, "bloco por fechar");
        result = result.slice(0, start) + result.slice(end + 1);
    }
    return result;
}

test("no stylesheet scales or loops an animation other than the spinner", async () => {
    for (const [name, css] of await stylesheets()) {
        assert.doesNotMatch(css, /scale\(/, `${name} usa scale(`);
        const checked = individualTransformAllowed.has(String(name)) ? withoutNoPreference(css) : css;
        assert.doesNotMatch(checked, /(^|[;{\s])(translate|rotate|scale)\s*:/m, `${name} usa propriedade de transformação individual`);
        for (const m of css.matchAll(/animation(?:-iteration-count)?\s*:[^;}]*infinite[^;}]*/g)) {
            assert.match(m[0], /pv-spin|pv-skeleton-shimmer|pv-envelope-pulse/, `${name}: animação infinita fora do spinner: ${m[0]}`);
        }
    }
});

test("reduced motion zeroes all four motion tokens", () => {
    const block = tokens.match(/@media\s*\(prefers-reduced-motion:\s*reduce\)\s*\{\s*:root\s*,\s*\.pv-page\s*,\s*\.account-page\s*\{([^}]*)\}/)?.[1] ?? "";
    for (const token of ["hover", "enter", "layer-in", "layer-out"]) {
        assert.match(block, new RegExp(`--motion-${token}:\\s*0ms`));
    }
});

test("the document header basis fits both 36 px and 44 px buttons and still wraps the next action", async () => {
    const tiles = await readFile(new URL("wwwroot/css/tiles.css", root), "utf8");
    const base = await readFile(new URL("wwwroot/css/base.css", root), "utf8");
    const avatar = Number(tiles.match(/\.pv-avatar--lg\s*\{[^}]*width:\s*(\d+)px/)?.[1]);
    const small = Number(base.match(/\.pv-iconbutton\s*\{[^}]*?width:\s*(\d+)px/)?.[1]);
    const coarse = Number(base.match(/pointer:\s*coarse\)\s*\{\s*\.pv-iconbutton\s*\{[^}]*width:\s*(\d+)px/)?.[1]);
    const official = await readFile(new URL("../../design-system/generated/tokens.css", import.meta.url), "utf8");
    const gap = Number(official.match(/--pv-space-3:\s*(\d+)px/)?.[1]);
    const basis = Number(drawer.match(/\[data-vault-document\] \.pv-detail__identity\s*\{[^}]*calc\(100% - (\d+)px\)/)?.[1]);
    assert.deepEqual([avatar, small, coarse, gap, basis], [48, 36, 44, 12, 120]);
    for (const button of [small, coarse]) {
        // primeira linha: ícone + (fechar ou voltar) + duas folgas cabem na base
        const fixed = avatar + button + 2 * gap;
        assert.ok(fixed <= basis, button + "px: " + fixed + " > " + basis);
        // e a folga restante não chega para mais uma ação (botão + folga), por isso as ações quebram
        assert.ok(basis - fixed < button + gap, "a folga deixaria uma ação na linha 1");
    }
});
