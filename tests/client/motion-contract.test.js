// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";

// Contrato de movimento partilhado do cofre Web: o movimento acompanha ações e estados reais, nunca decora.
//  1. As durações vêm dos tokens --motion-*, que valem 0 ms em prefers-reduced-motion: reduce.
//  2. Uma transição/animação que não use os tokens só é aceite em modo "no-preference" ou como "none".
//  3. As únicas animações infinitas são indicadores de pendente (spinner), cada uma com a sua exceção em movimento reduzido.

const root = new URL("../../src/PocketVault.Web/wwwroot/", import.meta.url);
const sheets = ["app.css", ...readdirSync(new URL("css/", root)).filter(name => name.endsWith(".css")).map(name => `css/${name}`)];
const read = path => readFileSync(new URL(path, root), "utf8");

/// Percorre o CSS e devolve cada declaração transition/animation (shorthand) e transition-/animation-duration/delay
/// (longhands de tempo) com o contexto @media em que está. Os restantes longhands (property, name, timing-function,
/// iteration-count...) não definem tempo e ficam de fora.
function motionDeclarations(css) {
    const found = [];
    const stack = [];
    let buffer = "";
    for (let index = 0; index < css.length; index++) {
        const char = css[index];
        if (char === "{") {
            stack.push(buffer.trim());
            buffer = "";
        } else if (char === "}") {
            const declaration = buffer.trim();
            if (declaration) collect(declaration, stack, found);
            stack.pop();
            buffer = "";
        } else if (char === ";") {
            collect(buffer.trim(), stack, found);
            buffer = "";
        } else buffer += char;
    }
    return found;
}

function collect(declaration, stack, found) {
    const match = /^((?:transition|animation)(?:-(?:duration|delay))?)\s*:\s*(.+)$/s.exec(declaration);
    if (!match) return;
    found.push({ property: match[1], value: match[2].trim(), context: stack.join(" | ") });
}

test("tokens.css zera todas as variáveis de movimento em movimento reduzido", () => {
    const css = read("tokens.css");
    const block = /@media \(prefers-reduced-motion: reduce\)\s*\{[\s\S]*?\n\}/.exec(css)?.[0] ?? "";
    for (const name of ["--motion-hover", "--motion-enter", "--motion-layer-in", "--motion-layer-out"])
        assert.match(block, new RegExp(`${name}:\\s*0ms`), `${name} deve valer 0ms`);
});

/// O reset universal de movimento reduzido (duração/atraso praticamente nulo) é a própria exceção que o contrato exige.
function isReducedMotionReset(item) {
    return /^(?:transition|animation)-(?:duration|delay)$/.test(item.property)
        && /prefers-reduced-motion:\s*reduce/.test(item.context)
        && /^(?:0|0?\.0*1)(?:ms|s)?(?:\s*!important)?$/.test(item.value);
}

/// Aplica o contrato 1+2 a uma folha de estilos e devolve as declarações que o violam.
function offendersOf(sheet, css) {
    const offenders = [];
    for (const item of motionDeclarations(css)) {
        const allowed = item.value.includes("var(--motion-") || item.value === "none"
            || item.context.includes("prefers-reduced-motion: no-preference") || item.context.includes("prefers-reduced-motion:no-preference")
            || item.value.includes("infinite")
            || isReducedMotionReset(item);
        if (!allowed) offenders.push(`${sheet}: ${item.property}: ${item.value}`);
    }
    return offenders;
}

test("transições e animações usam os tokens, none, ou existem só em no-preference", () => {
    const offenders = sheets.flatMap(sheet => offendersOf(sheet, read(sheet)));
    assert.deepEqual(offenders, [], "movimento fora do contrato (usa var(--motion-*) ou limita a no-preference)");
});

test("longhands de duração e atraso também respeitam o contrato", () => {
    for (const property of ["transition-duration", "animation-duration", "transition-delay", "animation-delay"]) {
        assert.equal(offendersOf("x.css", `.a { ${property}: 300ms; }`).length, 1, `${property} literal tem de ser detetado`);
        assert.deepEqual(offendersOf("x.css", `.a { ${property}: var(--motion-hover); }`), [], `${property} com token é válido`);
        assert.deepEqual(offendersOf("x.css", `@media (prefers-reduced-motion: no-preference) { .a { ${property}: 300ms; } }`), [],
            `${property} literal em no-preference é válido`);
    }
    assert.deepEqual(offendersOf("x.css", `.a { transition-duration: none; }`), []);
});

test("o reset de movimento reduzido (.01ms !important) só é aceite dentro de prefers-reduced-motion: reduce", () => {
    const reset = "*, *::before, *::after { animation-duration: .01ms !important; transition-duration: .01ms !important; }";
    assert.deepEqual(offendersOf("x.css", `@media (prefers-reduced-motion: reduce) { ${reset} }`), []);
    assert.equal(offendersOf("x.css", reset).length, 2, "fora de reduce o mesmo valor é movimento literal");
});

test("propriedades que não são duração/atraso (timing-function, name, iteration-count) não são tratadas como violação", () => {
    assert.deepEqual(offendersOf("x.css", `.a { transition-property: color; animation-name: x; transition-timing-function: ease; animation-iteration-count: 1; }`), []);
});

test("só os indicadores de pendente (spinner, skeleton, envelope à espera) animam sem fim e todos têm exceção em movimento reduzido", () => {
    for (const sheet of sheets) {
        const css = read(sheet);
        const infinite = motionDeclarations(css).filter(item => item.value.includes("infinite"));
        for (const item of infinite) assert.match(item.value, /^(?:pv-spin|pv-skeleton-shimmer|pv-envelope-pulse)\b/, `${sheet}: animação infinita não permitida (${item.value})`);
        if (infinite.length > 0) {
            const reduced = motionDeclarations(css).filter(item => item.context.includes("prefers-reduced-motion: reduce") && item.value === "none");
            assert.ok(reduced.length > 0, `${sheet}: o spinner precisa de animation: none em prefers-reduced-motion: reduce`);
        }
    }
});

// --- S4: um só conjunto de tokens, curvas lidas do token e saída com consumidor ---------------------------

const clientRoot = new URL("../../src/PocketVault.Web/Client/", import.meta.url);
const readClient = path => readFileSync(new URL(path, clientRoot), "utf8");
const stripComments = text => text.replace(/\/\*[\s\S]*?\*\//g, "").replace(/(^|[^:])\/\/.*$/gm, "$1");
const blockOf = (css, selector) => {
    const start = css.indexOf(selector);
    return start < 0 ? "" : css.slice(start, css.indexOf("}", start));
};

test("tokens.css tem um só conjunto de durações: o âmbito da aplicação não volta a defini-las", () => {
    const css = read("tokens.css");
    const application = blockOf(css, ".pv-page, .account-page {");
    assert.ok(application.length > 0, "o bloco da variante de aplicação continua a existir");
    assert.doesNotMatch(application, /--motion-/, "a variante de aplicação não pode redefinir --motion-*");
    const rootBlock = blockOf(css, ":root {");
    for (const [name, token] of [["hover", "fast"], ["enter", "fast"], ["layer-in", "base"], ["layer-out", "exit"]])
        assert.match(rootBlock, new RegExp(`--motion-${name}:\\s*var\\(--pv-motion-duration-${token}\\)`), `--motion-${name} lê --pv-motion-duration-${token}`);
});

test("as curvas e a escala do diálogo vêm dos tokens, e nenhuma duração é literal fora deles", () => {
    const rootBlock = blockOf(read("tokens.css"), ":root {");
    assert.match(rootBlock, /--motion-ease-enter:\s*var\(--pv-motion-easing-enter\)/);
    assert.match(rootBlock, /--motion-ease-exit:\s*var\(--pv-motion-easing-exit\)/);
    assert.match(rootBlock, /--motion-scale-dialog:\s*var\(--pv-motion-scale-dialog\)/);
    assert.match(rootBlock, /--shadow-drawer:\s*var\(--pv-shadow-drawer\)/);
    // O atraso da cascata (20 ms), o período do pulso do envelope (1,8 s) e o fade da pesquisa (100 ms, decisão de produto) não existem
    // em --pv-motion-*; são as únicas durações literais permitidas aqui, todas com 0 ms em movimento reduzido (ver motion-pack.test.js).
    const literalAllowed = new Set(["--motion-stagger", "--motion-pulse", "--motion-search-fade"]);
    const literal = [...rootBlock.matchAll(/(--motion-[a-z-]+):\s*([^;]+);/g)].filter(([, name, value]) => !literalAllowed.has(name) && /^\d/.test(value.trim()) && value.trim() !== "0ms");
    assert.deepEqual(literal.map(match => match[0]), [], "--motion-* só aponta para --pv-motion-*");
    const script = stripComments(readClient("ui/motion.js"));
    assert.doesNotMatch(script, /\b\d+(?:\.\d+)?\s*ms\b/, "motion.js não escreve durações");
    assert.doesNotMatch(script, /["'`]ease(?:-out|-in|-in-out)?["'`]/, "motion.js não escreve curvas literais");
    assert.match(script, /--motion-ease-enter/);
    assert.match(script, /--motion-ease-exit/);
});

test("--motion-layer-out tem consumidor: a saída da gaveta e do diálogo", () => {
    assert.match(stripComments(readClient("ui/motion.js")), /--motion-layer-out/);
    const page = readClient("security/vault-page.js");
    assert.match(page, /motion\.leave\(e\.drawer/, "fechar a gaveta usa leave");
    assert.match(page, /createVaultDialogs\(doc,\s*motion\)/, "os diálogos recebem o mesmo movimento");
    assert.match(readClient("ui/vault-dialogs.js"), /motion\.dialog\(dialog\)/);
    assert.match(readClient("ui/vault-dialogs.js"), /motion\.leave\(dialog/);
});

test("o movimento não é importado por Client/security e não lê conteúdo", () => {
    const security = new URL("security/", clientRoot);
    for (const name of readdirSync(security).filter(file => file.endsWith(".js")))
        assert.doesNotMatch(readFileSync(new URL(name, security), "utf8"), /from\s*["'][^"']*\/ui\/motion\.js["']/, `${name} importa motion.js`);
    const script = stripComments(readClient("ui/motion.js"));
    for (const reading of [".value", "textContent", "innerText", "innerHTML", "getAttribute", "dataset", "fetch(", "localStorage", "sessionStorage", "indexedDB"])
        assert.ok(!script.includes(reading), `motion.js não pode conter ${reading}`);
});

test("a gaveta sobreposta usa a sombra do token e não uma própria", () => {
    const css = read("css/drawer.css");
    assert.match(css, /box-shadow:\s*var\(--shadow-drawer\)/);
    assert.doesNotMatch(css, /-12px 0 32px/);
});
