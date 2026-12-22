// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// /account segue o design system (redesenho de 2026-11-25): só tokens, movimento pelos tokens e desligado com movimento
// reduzido, uma só ação primária e menos texto. Análise estática dos ficheiros: sem browser.
import { expandAccountPanels } from "./account-markup.js";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFileSync(new URL(path, web), "utf8").replace(/\r\n/g, "\n");
const stripComments = text => text.replace(/\/\*[\s\S]*?\*\//g, "");
const css = stripComments(read("wwwroot/css/account.css"));
const razor = expandAccountPanels(read("Components/Pages/Account.razor"));

// Todas as definições de propriedades personalizadas: a folha, os nomes do cofre e os tokens oficiais.
const definitions = new Map();
for (const source of [css, stripComments(read("wwwroot/tokens.css")).replace(/\.admin-app\[data-theme="light"\]\s*\{[^}]*\}/, "").replace(/html\[data-(?:theme="light"|motion="reduced")\][^{]*\{[^}]*\}/g, ""), readFileSync(new URL("../../design-system/generated/tokens.css", import.meta.url), "utf8")])
    for (const match of source.matchAll(/(--[a-z0-9-]+)\s*:\s*([^;]+);/g)) definitions.set(match[1], match[2].trim()); // a última definição vence (o âmbito .account-page redefine o tipo)

function resolvesToDesignSystem(name, seen = new Set()) {
    if (name.startsWith("--pv-")) return definitions.has(name);
    if (seen.has(name) || !definitions.has(name)) return false;
    seen.add(name);
    const names = [...definitions.get(name).matchAll(/var\(\s*(--[a-z0-9-]+)/g)].map(match => match[1]);
    return names.length > 0 && names.every(next => resolvesToDesignSystem(next, seen));
}

/// Declarações (propriedade, valor) fora dos parâmetros de @media.
function declarations(text) {
    const result = [];
    for (const rule of text.matchAll(/([^{}]+)\{([^{}]*)\}/g))
        for (const declaration of rule[2].split(";")) {
            const index = declaration.indexOf(":");
            if (index > 0) result.push({ selector: rule[1].trim(), property: declaration.slice(0, index).trim(), value: declaration.slice(index + 1).trim() });
        }
    return result;
}

test("account.css: todo o var(--x) resolve para um token --pv-* do design system", () => {
    const used = [...new Set([...css.matchAll(/var\(\s*(--[a-z0-9-]+)/g)].map(match => match[1]))];
    assert.ok(used.length > 30, "a folha devia usar tokens");
    const outside = used.filter(name => !resolvesToDesignSystem(name));
    assert.deepEqual(outside, []);
});

test("account.css: sem cores, raios, espaçamentos, tamanhos ou durações literais (grelha de 4/8 px por tokens)", () => {
    const literal = /(?<![\w.-])-?\d*\.?\d+(px|rem|ms)\b|(?<![\w.-])\d+(\.\d+)?s\b/;
    const offenders = declarations(css)
        .filter(item => !/^(width|height)$/.test(item.property) || !/^1px$/.test(item.value)) // a região viva vazia (1 px) não é layout
        .filter(item => literal.test(item.value.replace(/var\([^)]*\)/g, "")))
        .map(item => `${item.selector} { ${item.property}: ${item.value} }`);
    assert.deepEqual(offenders, []);
    assert.doesNotMatch(css, /#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(/);
    assert.doesNotMatch(css, /box-shadow:\s*[^;]*\d+px/, "sem sombras literais");
});

test("account.css: o movimento só existe em no-preference, com tokens --pv-motion-*, e há bloco para movimento reduzido", () => {
    const noPreference = /@media \(prefers-reduced-motion: no-preference\)\s*\{([\s\S]*?)\n\}\n/.exec(css)?.[1] ?? "";
    assert.ok(noPreference.length > 500, "falta o bloco prefers-reduced-motion: no-preference");
    const reduce = /@media \(prefers-reduced-motion: reduce\)\s*\{([\s\S]*)\}\s*$/.exec(css)?.[1] ?? "";
    assert.match(reduce, /animation:\s*none/);
    assert.match(reduce, /transition:\s*none/);
    for (const token of ["--pv-motion-duration-base", "--pv-motion-duration-fast", "--pv-motion-easing-enter", "--pv-motion-stagger-step", "--pv-motion-stagger-max", "--pv-motion-distance-shift"])
        assert.ok(noPreference.includes(token), `o bloco de movimento devia usar ${token}`);
    // Fora do bloco não há transições nem animações (só o «none» do movimento reduzido).
    const outside = css.replace(noPreference, "").replace(reduce, "");
    const motion = declarations(outside).filter(item => /^(transition|animation)(-|$)/.test(item.property));
    assert.deepEqual(motion.map(item => `${item.selector} { ${item.property}: ${item.value} }`), []);
    // Pelos tokens: nenhuma duração ou curva literal dentro do bloco.
    const literal = declarations(noPreference).filter(item => /^(transition|animation)/.test(item.property) && !item.value.startsWith("pv-spin")
        && /(?<![\w.-])\d*\.?\d+m?s\b|\bease(-in|-out|-in-out)?\b|cubic-bezier|\blinear\b/.test(item.value.replace(/var\([^)]*\)/g, "").replace(/calc\([^)]*\)/g, "")));
    assert.deepEqual(literal.map(item => `${item.selector} { ${item.property}: ${item.value} }`), []);
    // A app não escala no pressionar (spec Desktop/Web) nem tem animações infinitas além do spinner.
    assert.doesNotMatch(css, /scale\(/);
    for (const match of css.matchAll(/animation[^;]*infinite[^;]*/g)) assert.match(match[0], /pv-spin/);
});

test("account.css: estados hover, active, disabled e focus-visible existem e o anel de foco é o do design system", () => {
    for (const selector of [".account-button:hover:not(:disabled)", ".account-button:active:not(:disabled)", ".account-button:disabled", ":focus-visible"])
        assert.ok(css.includes(selector), selector);
    assert.match(css, /outline:\s*var\(--pv-stroke-focus\)\s+solid\s+var\(--focus-ring\)/);
});

test("a altura animada das secções recolhíveis usa ::details-content com interpolate-size e há uma só zona de perigo recolhida no fim", () => {
    assert.match(css, /interpolate-size:\s*allow-keywords/);
    assert.match(css, /::details-content/);
    const authenticated = razor.slice(razor.indexOf("data-account-authenticated"));
    const danger = authenticated.indexOf('<details class="account-danger"');
    assert.ok(danger > authenticated.indexOf('account-support-title'), "a zona de perigo vem depois de Apoiar o projeto");
    assert.doesNotMatch(authenticated.slice(danger, danger + 40), /\sopen[\s>]/, "a zona de perigo começa recolhida");
    const tail = authenticated.slice(danger);
    for (const marker of ["data-account-revoke-others", "data-account-devices", "data-account-delete-open"]) assert.ok(tail.includes(marker), `${marker} fica dentro da zona recolhida`);
    for (const marker of ["data-account-profile-name", "data-account-totp-begin", "data-account-recovery-generate", "account-support-title"])
        assert.ok(authenticated.indexOf(marker) < danger, `${marker} está visível à entrada`);
});

test("/account: uma só ação primária (Voltar ao cofre); nenhum botão do markup nem do cliente é primário", () => {
    assert.equal((razor.match(/account-button--primary/g) || []).length, 0);
    const authenticated = razor.slice(razor.indexOf("data-account-authenticated"));
    const primaries = [...authenticated.matchAll(/<a class="([^"]*account-signin[^"]*)"[^>]*>([^<]*)</g)].filter(match => !match[1].includes("account-signin--secondary"));
    assert.deepEqual(primaries.map(match => match[2]), ["Voltar ao cofre"]);
    for (const file of ["Client/account/profile-name.js"]) assert.doesNotMatch(read(file), /account-button--primary/, file);
});

test("/account: menos texto (títulos curtos, no máximo uma frase de apoio e listas em vez de parágrafos)", () => {
    const markup = razor.replace(/@\*[\s\S]*?\*@/g, " ");
    const words = text => text.replace(/<svg[\s\S]*?<\/svg>/g, " ").replace(/<[^>]+>/g, " ").replace(/@\w[\w.]*/g, " ").split(/\s+/).filter(Boolean).length;
    assert.ok(words(markup) <= 380, `o markup tem ${words(markup)} palavras (antes: 468)`);
    for (const heading of markup.matchAll(/<h[123][^>]*>([\s\S]*?)<\/h[123]>/g)) assert.ok(words(heading[1]) <= 5, `título longo: ${heading[1].trim()}`);
    for (const paragraph of markup.matchAll(/<p(?:\s[^>]*)?>([\s\S]*?)<\/p>/g)) assert.ok(words(paragraph[1]) <= 32, `parágrafo longo: ${paragraph[1].trim().slice(0, 50)}`);
    // O que explica mais está num «Saber mais» recolhível.
    assert.ok((markup.match(/<details class="account-more">/g) || []).length >= 2);
});
