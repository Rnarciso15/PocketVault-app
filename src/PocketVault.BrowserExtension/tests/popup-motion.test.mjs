// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Contrato de movimento e de alvos do popup e da barra de guardar (fatia S6 de docs/ux/principios-ux-animacao-2026-11-13.md).
// Análise estática: o popup é classe A (frequente), por isso só cor, nada que atrase, tudo por tokens; a moldura (iframe)
// injetada em páginas de terceiros nunca é animada e continua a ser verificada por `styleIntact`.
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const read = async relative => (await readFile(path.join(root, relative), "utf8")).replace(/\r\n/g, "\n");
const popupCss = await read("src/popup/popup.css");
const barCss = await read("src/save-prompt/bar.css");
const popupHtml = await read("src/popup/index.html");
const barHtml = await read("src/save-prompt/bar.html");
const popupScript = await read("src/popup/index.js");
const contentScript = await read("src/save-prompt/content.js");
const tokens = await readFile(path.resolve(root, "../../design-system/generated/extension-tokens.css"), "utf8");

const stylesheets = { "popup.css": popupCss, "bar.css": barCss };

/** Regras de topo (fora de @media/@keyframes) como pares selector/corpo; os blocos @ vêm à parte. */
function rules(css) {
    const result = [];
    const pattern = /([^{}]+)\{([^{}]*)\}/g;
    for (const match of css.replace(/\/\*[\s\S]*?\*\//g, "").matchAll(pattern)) result.push({ selector: match[1].trim(), body: match[2] });
    return result;
}
function declarations(css, property) {
    return [...css.matchAll(new RegExp(`(?:^|[;{\\s])(${property}[a-z-]*)\\s*:\\s*([^;}]+)`, "g"))].map(match => ({ name: match[1], value: match[2].trim() }));
}
function atBlock(css, header) {
    const start = css.indexOf(header);
    if (start < 0) return "";
    let depth = 0;
    for (let index = css.indexOf("{", start); index < css.length; index++) {
        if (css[index] === "{") depth++;
        else if (css[index] === "}" && --depth === 0) return css.slice(css.indexOf("{", start) + 1, index);
    }
    return "";
}

test("o movimento usa só tokens: nenhuma duração nem curva literal em transition/animation", () => {
    for (const [name, css] of Object.entries(stylesheets)) {
        const reduced = atBlock(css, "@media (prefers-reduced-motion: reduce)");
        const outside = css.replace(reduced, "");
        for (const { name: property, value } of [...declarations(outside, "transition"), ...declarations(outside, "animation")]) {
            const withoutTokens = value.replace(/var\(--pv-motion-[a-z-]+\)/g, "");
            assert.doesNotMatch(withoutTokens, /\b\d*\.?\d+m?s\b/, `${name}: duração literal em ${property}: ${value}`);
            assert.doesNotMatch(withoutTokens, /cubic-bezier|steps\(|\bease(-in|-out|-in-out)?\b/, `${name}: curva literal em ${property}: ${value}`);
        }
    }
});

test("todos os tokens de movimento usados existem no design system gerado", () => {
    for (const [name, css] of Object.entries(stylesheets)) {
        for (const [, token] of css.matchAll(/var\((--pv-motion-[a-z-]+)\)/g)) {
            assert.match(tokens, new RegExp(`${token}:`), `${name}: ${token} não existe em extension-tokens.css`);
        }
    }
});

test("o popup tem transições de cor por token e o bloco prefers-reduced-motion as desliga", () => {
    assert.match(popupCss, /transition:[^;]*var\(--pv-motion-duration-fast\)/);
    for (const [name, css] of Object.entries(stylesheets)) {
        const reduced = atBlock(css, "@media (prefers-reduced-motion: reduce)");
        assert.notEqual(reduced, "", `${name}: falta o bloco @media (prefers-reduced-motion: reduce)`);
        assert.match(reduced, /transition:\s*none/, `${name}: o movimento reduzido tem de desligar as transições`);
    }
    assert.match(atBlock(popupCss, "@media (prefers-reduced-motion: reduce)"), /animation:\s*none/);
});

test("só cor e opacidade em transição: nada de deslocamento, tamanho ou escala", () => {
    for (const [name, css] of Object.entries(stylesheets)) {
        const reduced = atBlock(css, "@media (prefers-reduced-motion: reduce)");
        // O interruptor (.checkbox-label input[type="checkbox"]) é a única exceção: o botão desliza com transform, como o Pv.Switch do Desktop.
        for (const { value } of declarations(withoutSwitch(css.replace(reduced, "")), "transition")) {
            for (const property of value.split(",").map(part => part.trim().split(/\s+/)[0])) {
                assert.match(property, /^(color|background-color|border-color|opacity|outline-color)$/, `${name}: transição de ${property}`);
            }
        }
        assert.doesNotMatch(withoutSwitch(css), /transition(-property)?:[^;]*\b(all|transform|translate|scale|width|height|top|left|margin|padding)\b/, `${name}: transição proibida`);
    }
});

test("nenhuma transição em campos (password incluída)", () => {
    for (const [name, css] of Object.entries(stylesheets)) {
        for (const { selector, body } of rules(css)) {
            if (!/transition/.test(body)) continue;
            if (selector.split(",").every(part => /^\.checkbox-label input\[type="checkbox"\](::before)?$/.test(part.trim()))) continue;   // interruptor: ver o teste abaixo
            assert.doesNotMatch(selector, /input|password|select|textarea|\*/i, `${name}: transição num campo: ${selector}`);
        }
    }
});

// Remove as regras do interruptor, que tem movimento próprio e testado à parte.
function withoutSwitch(css) {
    return css.replace(/\.checkbox-label input\[type="checkbox"\](?:::before)?\s*\{[^}]*\}/g, "");
}

test("o interruptor desliza só com transform, por tokens, e desliga o movimento em prefers-reduced-motion", () => {
    const rule = /\.checkbox-label input\[type="checkbox"\]::before\s*\{([^}]*)\}/.exec(popupCss);
    assert.ok(rule, "falta o botão do interruptor");
    assert.match(rule[1], /transition:\s*transform var\(--pv-motion-duration-fast\) var\(--pv-motion-easing-enter\)/);
    assert.match(popupCss, /input\[type="checkbox"\]:checked::before \{ transform: translateX\(16px\); \}/);
    assert.match(atBlock(popupCss, "@media (prefers-reduced-motion: reduce)"), /checkbox-label input\[type="checkbox"\]::before \{ transition: none; \}/);
});

test("o popup e o cartão de guardar só têm uma animação (o indicador de ocupado), sem movimento de layout", () => {
    assert.deepEqual([...popupCss.matchAll(/@keyframes\s+([\w-]+)/g)].map(match => match[1]), ["pv-spin"]);
    assert.match(atBlock(popupCss, "@keyframes pv-spin"), /transform:\s*rotate\(360deg\)/);
    assert.deepEqual([...barCss.matchAll(/@keyframes\s+([\w-]+)/g)].map(match => match[1]), ["pv-spin"]);
    assert.doesNotMatch(barCss.replace(/@keyframes pv-spin \{[^}]*\}/, ""), /transform|translate|scale\(/);
    assert.match(barCss, /animation:\s*pv-spin calc\(var\(--pv-motion-duration-slow\) \* 2\) linear infinite/);
});

test("o indicador de ocupado é CSS, decorativo, em movimento linear e com duração derivada de token", () => {
    assert.match(popupHtml, /<span class="spinner" aria-hidden="true"><\/span>/);
    assert.match(popupCss, /\.spinner\s*\{[^}]*animation:\s*pv-spin calc\(var\(--pv-motion-duration-slow\) \* 2\) linear infinite/);
    assert.match(popupCss, /\.spinner\s*\{[^}]*border-top-color:\s*var\(--accent\)/);
    assert.doesNotMatch(atBlock(popupCss, "@media (forced-colors: active)"), /var\(--/);
});

test("a moldura injetada nunca é animada e continua a ser validada por styleIntact", () => {
    assert.match(contentScript, /function styleIntact\(frame, snapshot\)/);
    assert.match(contentScript, /Object\.entries\(snapshot\)\.every\(\(\[name, value\]\) => frame\.style\.getPropertyValue\(name\) === value/);
    assert.match(contentScript, /opacity: "1"/);
    assert.match(contentScript, /transform: "none"/);
    assert.doesNotMatch(contentScript, /transition|\.animate\(|@keyframes|requestAnimationFrame/);
    assert.doesNotMatch(popupScript, /save-prompt\/content/);
});

test("nenhum style em linha nem manipulação de estilo no popup e na barra", async () => {
    assert.doesNotMatch(popupHtml, /\sstyle=/i);
    assert.doesNotMatch(barHtml, /\sstyle=/i);
    assert.doesNotMatch(popupHtml + barHtml, /<script(?![^>]*\ssrc=)[^>]*>/i, "sem script em linha");
    for (const file of ["src/popup/index.js", "src/popup/save-prompt-settings.js", "src/save-prompt/bar.js", "src/save-prompt/bar-controller.js", "src/save-prompt/bar-model.js"]) {
        assert.doesNotMatch(await read(file), /\.style\b|cssText|setAttribute\(\s*["']style["']|insertAdjacentHTML|innerHTML/, `${file}: manipula estilo ou HTML`);
    }
    for (const css of Object.values(stylesheets)) assert.doesNotMatch(css, /@import|url\(\s*["']?https?:|unsafe-inline/);
});

/** Tamanho visual de uma regra + ampliação da área de clique (`inset` negativo do ::after) em px. */
function hitArea(selector, extraSelectors = []) {
    const base = rules(popupCss).filter(rule => [selector, ...extraSelectors].includes(rule.selector));
    const size = property => Math.max(0, ...base.flatMap(rule => [...rule.body.matchAll(new RegExp(`(?:^|[;\\s])${property}:\\s*(\\d+)px`, "g"))].map(match => Number(match[1]))));
    const pseudo = rules(popupCss).find(rule => rule.selector === `${selector}::after`);
    assert.ok(pseudo, `falta ${selector}::after`);
    assert.match(pseudo.body, /content:\s*""/);
    assert.match(pseudo.body, /position:\s*absolute/);
    const grow = Number(/inset:\s*-(\d+)px/.exec(pseudo.body)?.[1]);
    assert.ok(Number.isFinite(grow), `${selector}::after sem inset negativo`);
    assert.ok(grow <= 4, `${selector}: a ampliação máxima é 4 px por lado para não sobrepor vizinhos`);
    return { width: Math.max(size("width"), size("min-width")) + 2 * grow, height: Math.max(size("height"), size("min-height")) + 2 * grow };
}

test("áreas de clique ≥ 36 px em icon-button, button-small e text-button, sem mudar o desenho", () => {
    const icon = hitArea(".icon-button");
    assert.ok(icon.width >= 36 && icon.height >= 36, `icon-button ${icon.width}x${icon.height}`);
    const small = hitArea(".button-small");
    assert.ok(small.height >= 36, `button-small altura ${small.height}`);
    const text = hitArea(".text-button");
    assert.ok(text.height >= 36, `text-button altura ${text.height}`);
    // O desenho mantém-se: tamanhos visuais originais.
    assert.match(popupCss, /\.icon-button \{[^}]*width: 34px;[^}]*height: 34px;/);
    assert.match(popupCss, /\.button-small \{ min-height: 32px;/);
    // O ::after só funciona com o botão como bloco de posicionamento.
    for (const selector of [".icon-button", ".button-small", ".text-button"]) {
        const base = rules(popupCss).find(rule => rule.selector === selector);
        assert.match(base.body, /position:\s*relative/, `${selector} precisa de position: relative`);
    }
});

test("os botões e itens do cartão de guardar têm área ≥ 36 px", () => {
    for (const selector of [".button", ".menu-item"]) {
        const base = rules(barCss).find(rule => rule.selector === selector);
        assert.ok(base, `falta ${selector} em bar.css`);
        assert.match(base.body, /min-height:\s*36px/, selector);
    }
    const more = rules(barCss).find(rule => rule.selector === ".icon-button");
    assert.match(more.body, /width:\s*32px/);
});

test("nenhum segredo em atributos: o texto de ocupado e o estado são literais", () => {
    assert.doesNotMatch(popupHtml, /<input[^>]*type="password"[^>]*\svalue=/i);
    assert.doesNotMatch(popupHtml, /data-[a-z-]*(password|secret|token)/i);
    const calls = [...popupScript.matchAll(/setAttribute\??\.?\(([^;]*?)\);/g)].map(match => match[1]);
    assert.ok(calls.length > 0);
    for (const args of calls) {
        assert.doesNotMatch(args, /passwordInput|\.value\b|\$\{[^}]*(password|operation|prepared|generation)/i,`setAttribute com dado sensível: ${args}`);
    }
    assert.doesNotMatch(popupScript, /dataset\./);
    assert.match(popupScript, /setAttribute\("aria-busy", "true"\)/);
    assert.match(popupScript, /setAttribute\("aria-busy", "false"\)/);
});

test("o indicador de ocupado só aparece depois de 175 ms, por constante nomeada", () => {
    assert.match(popupScript, /const BUSY_INDICATOR_DELAY_MS = 175;/);
    assert.match(popupScript, /setTimeout\([\s\S]*?\}, BUSY_INDICATOR_DELAY_MS\);/);
    assert.match(popupHtml, /<p id="unlock-progress" class="inline-status" role="status" hidden>/);
});
