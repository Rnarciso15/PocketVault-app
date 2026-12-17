// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// A landing é a referência canónica: estes testes provam que os tokens e o rodapé do Design System coincidem com ela
// e impedem que a landing derive em silêncio (novas cores fora dos tokens).
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { ROOT, loadTokens, resolveTokens, loadAliases } from "../tools/lib/tokens.mjs";
import { renderFooter, normalizeMarkup } from "../components/footer/render-footer.mjs";

const repo = join(ROOT, "..");
const read = file => readFileSync(join(repo, file), "utf8").replace(/\r\n/g, "\n");
const { values } = resolveTokens(loadTokens().flat);
const landing = loadAliases().landing;

test("o :root de marketing/styles.css tem exatamente os valores dos tokens (aliases da landing)", () => {
    const css = read("marketing/styles.css");
    const root = /:root\s*{([^}]*)}/.exec(css)[1];
    const declared = Object.fromEntries([...root.matchAll(/(--[a-z-]+)\s*:\s*([^;]+);/g)].map(m => [m[1], m[2].trim()]));
    for (const [legacy, id] of Object.entries(landing)) {
        assert.ok(legacy in declared, `a landing deixou de declarar ${legacy}`);
        assert.equal(declared[legacy], String(values.get(id)), `${legacy}: landing=${declared[legacy]} token ${id}=${values.get(id)}`);
    }
});

test("a pilha tipográfica da landing é o token font.family.sans", () => {
    const css = read("marketing/styles.css");
    assert.ok(css.includes(`font-family: ${values.get("font.family.sans")};`));
});

test("o rodapé canónico (contexto landing) reproduz o rodapé de marketing/index.html (PT)", () => {
    const html = read("marketing/index.html");
    const actual = /<footer class="site-footer">[\s\S]*?<\/footer>/.exec(html)[0];
    assert.equal(normalizeMarkup(renderFooter({ lang: "pt-PT", context: "landing" })), normalizeMarkup(actual));
});

test("o rodapé canónico (contexto landing) reproduz o rodapé de marketing/en/index.html (EN)", () => {
    const html = read("marketing/en/index.html");
    const actual = /<footer class="site-footer">[\s\S]*?<\/footer>/.exec(html)[0];
    assert.equal(normalizeMarkup(renderFooter({ lang: "en", context: "landing", logoSrc: "../assets/favicon.webp" })), normalizeMarkup(actual));
});

test("as cores usadas na landing são tokens ou resíduos documentados (sem deriva)", () => {
    const known = new Set([...values.values()].map(v => String(v).toLowerCase()));
    const residuals = new Set(Object.keys(JSON.parse(read("design-system/tests/landing-residuals.json")).hex));
    const normalize = hex => (hex.length === 4 ? "#" + [...hex.slice(1)].map(c => c + c).join("") : hex).toLowerCase();
    const unknown = new Set();
    for (const file of ["marketing/styles.css", "marketing/public-pages.css"])
        for (const match of read(file).replace(/\/\*[\s\S]*?\*\//g, "").matchAll(/#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})\b/g)) {
            const hex = normalize(match[0]);
            if (!known.has(hex) && !residuals.has(hex)) unknown.add(hex);
        }
    assert.deepEqual([...unknown], [], "cor nova na landing: acrescenta um token ou justifica em design-system/tests/landing-residuals.json");
});

test("a landing continua só grafite: sem prefers-color-scheme nem alternância de tema", () => {
    for (const file of ["marketing/styles.css", "marketing/public-pages.css", "marketing/main.js", "marketing/navigation.js"]) {
        assert.doesNotMatch(read(file), /prefers-color-scheme|data-theme|colorScheme\s*=/i, file);
    }
    assert.match(read("marketing/styles.css"), /color-scheme:\s*dark/);
});

test("ligação direta ao diálogo legal: #legal=terms|cookies|privacy abre um painel do módulo partilhado (landing PT e EN)", () => {
    const script = read("design-system/components/legal/legal-dialog.js");
    assert.match(script, /#legal=\(terms\|cookies\|privacy\)/);
    assert.match(read("marketing/legal-dialog.js"), /mountLegalDialog/);
    for (const page of ["marketing/index.html", "marketing/en/index.html"]) {
        const html = read(page);
        for (const id of ["terms", "cookies", "privacy"]) assert.ok(html.includes(`data-legal-document="${id}"`), `${page}: botão ${id}`);
        assert.ok(!html.includes("data-legal-panel="), `${page}: painéis duplicados na página`);
    }
});
