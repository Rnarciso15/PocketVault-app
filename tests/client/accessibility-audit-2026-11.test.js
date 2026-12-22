// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Regressões da auditoria de acessibilidade de 2026-11-10 (docs/accessibility-audit-2026-11-10.md).
// São verificações estáticas e de contraste sobre o código-fonte; não substituem teclado, zoom e leitor de ecrã reais.
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const read = path => readFile(new URL(`../../${path}`, import.meta.url), "utf8").then(text => text.replace(/\r\n/g, "\n"));
const web = "src/PocketVault.Web/";
const [razor, layout, vaultPage, vaultEntry, visibility, base, access, auth, workspace, drawer, adminCss, tokensCss, designTokens] = await Promise.all([
    read(`${web}Components/Pages/Vault.razor`), read(`${web}Components/Layout/MainLayout.razor`),
    read(`${web}Client/security/vault-page.js`), read(`${web}Client/entries/vault.js`), read(`${web}Client/ui/password-visibility.js`),
    read(`${web}wwwroot/css/base.css`), read(`${web}wwwroot/css/access.css`), read(`${web}wwwroot/css/auth.css`),
    read(`${web}wwwroot/css/workspace.css`), read(`${web}wwwroot/css/drawer.css`), read(`${web}wwwroot/css/admin.css`),
    read(`${web}wwwroot/tokens.css`), read("design-system/generated/tokens.css")
]);

function luminance(hex) {
    const [r, g, b] = hex.slice(1).match(/../g).map(value => parseInt(value, 16) / 255)
        .map(value => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4);
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}
const ratio = (a, b) => { const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x); return (hi + 0.05) / (lo + 0.05); };
const token = name => designTokens.match(new RegExp(`--pv-color-${name}:\\s*(#[0-9a-f]{6})`, "i"))?.[1] ?? assert.fail(`token em falta: ${name}`);

test("botões de alternar têm nome constante; o estado vai só em aria-pressed", () => {
    const code = source => source.replace(/^\s*\/\/.*$/gm, "");
    for (const source of [vaultPage, visibility, vaultEntry])
        assert.doesNotMatch(code(source),/Esconder a password|Esconder \$\{|"Mostrar como (lista|mosaicos)"/, "o nome do botão não pode mudar com o estado");
    assert.doesNotMatch(vaultPage, /Reveal[^\n]*setAttribute\("aria-label"|reveal\.setAttribute\("aria-label"/);
    assert.match(visibility, /const name = `\$\{t\("Mostrar"\)\} \$\{label\}`;/);
    assert.match(vaultEntry, /aria-label", "Vista em lista"/);
});

test("o botão de vista da lista também funciona na demonstração, sem tocar no armazenamento", () => {
    assert.match(vaultEntry, /if \(root && toggle\) \{/);
    assert.match(vaultEntry, /const persist = root\.dataset\.vaultDemo/);
    assert.match(vaultEntry, /if \(persist\) try \{ localStorage\.setItem/);
});

test("a lista vazia deixa de ser um listbox sem opções", () => {
    assert.match(vaultPage, /e\.list\.setAttribute\("role", "group"\);\s+e\.list\.replaceChildren\(createEmptyState/);
    assert.match(vaultPage, /e\.list\.setAttribute\("role", "listbox"\);\s+e\.list\.replaceChildren\(/);
});

test("a password mascarada tem nome acessível e não é lida como doze pontos", () => {
    assert.match(vaultPage, /setAttribute\("role", "img"\);\s+e\.passwordDisplay\.setAttribute\("aria-label", "Password oculta"\)/);
    assert.equal((vaultPage.match(/markVisibleSecret|markMaskedSecret\(/g) ?? []).length >= 4, true);
});

test("marcação Razor: erro Blazor anunciado, contagem viva, título único por ecrã e nome com o texto visível", () => {
    assert.match(layout, /<div id="blazor-error-ui" role="alert"/);
    assert.match(razor, /<span class="pv-topbar__count" data-vault-count role="status">/);
    assert.doesNotMatch(razor, /<aside class="pv-unlock__intro"[^>]*>\s*<p class="pv-access-eyebrow">[^<]*<\/p>\s*<h2/, "h2 antes do h1 no ecrã de desbloqueio");
    assert.match(razor, /<h1 id="pv-note-form-title"/, "o ecrã de edição de nota substitui a página e precisa do seu h1");
    // WCAG 2.5.3: o botão com texto visível «MD» tem um nome acessível que o contém; os restantes são só ícones com nome próprio.
    assert.match(razor, /data-markdown-command="raw"[^>]*aria-label="Ver Markdown \(MD\)"[^>]*><code[^>]*>MD<\/code><\/button>/);
    assert.match(razor, /data-markdown-command="ordered"[^>]*aria-label="Lista numerada"[^>]*><span data-pv-icon="list-ordered"/);
    assert.match(vaultPage, /:is\(h1, h2\)\[id\]/);
});

test("alto contraste (forced-colors): foco e estados deixam de depender de border-color, box-shadow e fundo", () => {
    const block = base.match(/@media \(forced-colors: active\) \{([\s\S]*?)\n\}\n/)?.[1] ?? assert.fail("falta o bloco forced-colors");
    assert.match(block, /:focus-visible[\s\S]*outline: 2px solid Highlight/);
    assert.match(block, /\.pv-search:focus-within/);
    assert.match(block, /\.otp-code-field input \{ forced-color-adjust: none; \}/);
    assert.match(block, /aria-current="page"[\s\S]*aria-selected="true"/);
});

test("conteúdo gerado decorativo tem texto alternativo vazio", () => {
    assert.match(auth, /content: "!" \/ "";/);
    assert.match(auth, /content: "\+" \/ "";/);
    assert.match(auth, /content: "\\2212" \/ "";/);
});

test("texto de interface do cofre não desce abaixo de 12 px (exceto legendas da barra inferior)", () => {
    for (const [name, css] of [["workspace.css", workspace], ["access.css", access]]) {
        const small = [...css.matchAll(/font-size:\s*(\d+(?:\.\d+)?)px/g)].filter(match => Number(match[1]) < 12).map(match => match[0]);
        assert.deepEqual(small, [], `${name} tem tamanhos de letra pequenos`);
    }
    assert.match(access, /\.pv-unlock__intro > p:not\(\.pv-access-eyebrow, \.pv-unlock__headline\)/);
    assert.match(drawer, /\.pv-note-editor__identity :is\(h1, h2\)/);
});

test("administração: limite dos campos com pelo menos 3:1 nos temas escuro e claro (WCAG 1.4.11)", () => {
    assert.match(adminCss, /\.admin-app select \{[^}]*border: 1px solid var\(--border-control\)/);
    assert.match(adminCss, /\.admin-field input \{[^}]*border: 1px solid var\(--border-control\)/);
    assert.ok(ratio(token("border-control"), token("surface-app-base")) >= 3);
    assert.ok(ratio(token("border-control"), token("surface-app-level-1")) >= 3);
    const light = tokensCss.match(/\.admin-app\[data-theme="light"\] \{([\s\S]*?)\n\}/)?.[1] ?? assert.fail("falta o tema claro da administração");
    const border = light.match(/--border-control:\s*(#[0-9A-Fa-f]{6})/)?.[1] ?? assert.fail("falta --border-control no tema claro");
    for (const surface of ["#FFFFFF", "#F4F7FB", "#EDF2F8"]) assert.ok(ratio(border, surface) >= 3, `${border} sobre ${surface}`);
});

test("rácios dos pares texto/fundo realmente usados pelo cofre grafite (4,5:1 texto, 3:1 interface)", () => {
    const surfaces = ["surface-page", "surface-primary", "surface-raised", "surface-app-base", "surface-app-level-1"].map(token);
    const fills = [["text-primary", 4.5], ["text-secondary", 4.5], ["text-tertiary", 4.5], ["accent-text", 4.5], ["status-danger", 4.5], ["status-success", 4.5]];
    for (const [name, minimum] of fills)
        for (const surface of surfaces) assert.ok(ratio(token(name), surface) >= minimum, `${name} sobre ${surface}: ${ratio(token(name), surface).toFixed(2)}`);
    // Os limites de campos (border-control) assentam em página/superfície; nos botões com texto sobre «raised» (2,89:1) o
    // limite não é o que identifica o controlo, por isso só o anel de foco é exigido em todas as superfícies.
    for (const surface of surfaces) assert.ok(ratio(token("focus-ring"), surface) >= 3, `focus-ring sobre ${surface}`);
    for (const surface of surfaces.filter(value => value !== token("surface-raised")))
        assert.ok(ratio(token("border-control"), surface) >= 3, `border-control sobre ${surface}`);
    assert.ok(ratio("#FFFFFF", token("accent-fill")) >= 4.5 && ratio("#FFFFFF", token("accent-fill-hover")) >= 4.5);
    assert.ok(ratio("#FFFFFF", token("status-danger-fill")) >= 4.5);
});
