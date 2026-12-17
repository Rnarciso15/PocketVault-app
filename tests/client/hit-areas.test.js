// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

// Fitts (13) e áreas de clique (14): o desenho do ícone-botão fica a 36 px, a área clicável sobe a 44 px por ::after,
// sem sobrepor vizinhos, e nenhum texto das folhas S1 desce abaixo de 12 px. Lê só o CSS (sem browser).

const root = new URL("../../src/PocketVault.Web/wwwroot/css/", import.meta.url);
const read = name => readFileSync(new URL(name, root), "utf8").replace(/\/\*[\s\S]*?\*\//g, "");

/// Regras com o contexto @media em que estão: [{ media, selector, body }]. Cada seletor de uma lista vira uma entrada.
function rules(css) {
    const found = [];
    const stack = [];
    let buffer = "";
    for (const char of css) {
        if (char === "{") {
            stack.push(buffer.trim());
            buffer = "";
        } else if (char === "}") {
            const header = stack.pop();
            if (header && !header.startsWith("@")) {
                const media = stack.filter(item => item.startsWith("@media")).join(" && ") || null;
                for (const selector of header.split(/,(?![^(]*\))/)) found.push({ media, selector: selector.trim().replace(/\s+/g, " "), body: buffer });
            }
            buffer = "";
        } else buffer += char;
    }
    return found;
}

const declaration = (body, property) => new RegExp(`(?:^|;|\\s)${property}\\s*:\\s*([^;]+)`).exec(body)?.[1].trim() ?? null;
const px = value => (value === null ? NaN : Number.parseFloat(value));
const COARSE = "@media (max-width: 720px), (pointer: coarse)";
const find = (list, selector, media = null) => list.filter(rule => rule.selector === selector && rule.media === media);

const base = rules(read("base.css"));
const shell = rules(read("shell.css"));
const drawer = rules(read("drawer.css"));

test("o ícone-botão mantém o desenho de 36 px e ganha uma área de clique de pelo menos 44 px por ::after", () => {
    const [button] = find(base, ".pv-iconbutton");
    assert.ok(button, "regra .pv-iconbutton em falta");
    assert.equal(px(declaration(button.body, "width")), 36);
    assert.equal(px(declaration(button.body, "height")), 36);
    assert.equal(declaration(button.body, "position"), "relative", "o ::after posiciona-se em relação ao botão");

    const [area] = find(base, ".pv-iconbutton::after");
    assert.ok(area, "regra .pv-iconbutton::after em falta");
    assert.equal(declaration(area.body, "content"), '""');
    assert.equal(declaration(area.body, "position"), "absolute");
    const inset = px(declaration(area.body, "inset"));
    assert.ok(inset <= -4, `inset ${inset}px: 36 + 2x4 = 44 px (o contorno de 1 px fica fora do bloco de posicionamento)`);
    assert.notEqual(declaration(area.body, "pointer-events"), "none", "a área ampliada tem de receber o clique");
});

test("com ponteiro grosso ou até 720 px o botão tem 44 px e a área não é ampliada de novo", () => {
    const [button] = find(base, ".pv-iconbutton", COARSE);
    assert.ok(button, "bloco coarse em falta");
    assert.equal(px(declaration(button.body, "width")), 44);
    assert.equal(px(declaration(button.body, "height")), 44);
    const [area] = find(base, ".pv-iconbutton::after", COARSE);
    assert.ok(area, "o ::after volta a 0 com ponteiro grosso, onde o botão já mede 44");
    assert.equal(px(declaration(area.body, "inset")), 0);
});

test("o ícone-botão dentro de um campo só se amplia na vertical (não colide com o segundo botão do campo)", () => {
    const [area] = find(base, ".pv-field-input .pv-iconbutton::after").concat(find(drawer, ".pv-field-input .pv-iconbutton::after"));
    assert.ok(area, "regra do campo em falta");
    const inset = declaration(area.body, "inset").split(/\s+/).map(px);
    assert.ok(inset[0] <= -4, "vertical ampliada");
    assert.equal(inset[1], 0, "horizontal sem ampliação");
});

test("entre áreas vizinhas do cabeçalho do detalhe há pelo menos 8 px (desenho 12 px + folga extra - 2 x 4 px)", () => {
    const designGap = 12; // --space-3, o gap do cabeçalho
    const extra = selector => {
        const [rule] = find(drawer, selector);
        assert.ok(rule, `regra ${selector} em falta`);
        return px(declaration(rule.body, "margin-inline-start") ?? declaration(rule.body, "margin-left"));
    };
    for (const selector of [".pv-drawer .pv-detail__head > .pv-iconbutton + .pv-iconbutton", ".pv-drawer :is([data-vault-entry], [data-vault-note]) .pv-detail__close"]) {
        assert.ok(designGap + extra(selector) - 8 >= 8, `${selector}: área a área < 8 px`);
    }
});

test("nas linhas de campo os dois ícone-botões (mostrar, copiar) ficam a pelo menos 16 px de desenho", () => {
    const [row] = find(drawer, ".pv-field dd");
    assert.ok(px(declaration(row.body, "gap").replace(/var\(--space-1\)/, "4px").replace(/var\(--space-4\)/, "16px")) >= 16);
    const [coarse] = find(drawer, ".pv-field dd", COARSE);
    assert.ok(coarse, "com ponteiro grosso as áreas não são ampliadas e o gap volta ao compacto");
});

test("na barra da pasta, Mudar o nome e Apagar (destrutivo) também ficam com 8 px entre áreas", () => {
    const [rule] = find(shell, ".pv-topbar__heading .pv-iconbutton + .pv-iconbutton");
    assert.ok(rule, "regra em falta");
    assert.ok(12 + px(declaration(rule.body, "margin-inline-start")) - 8 >= 8);
    const [coarse] = find(shell, ".pv-topbar__heading .pv-iconbutton + .pv-iconbutton", COARSE);
    assert.ok(coarse, "com ponteiro grosso volta a 0");
});

test("nenhuma folha da fatia declara texto abaixo de 12 px", () => {
    for (const name of ["base.css", "shell.css", "drawer.css"]) {
        const css = read(name);
        for (const match of css.matchAll(/font-size\s*:\s*([\d.]+)(px|rem|em)/g)) {
            const size = Number(match[1]) * (match[2] === "px" ? 1 : 16);
            assert.ok(size >= 12, `${name}: font-size ${match[1]}${match[2]} < 12 px`);
        }
    }
});

test("o «Ctrl K» da pesquisa usa 12 px", () => {
    const [kbd] = find(shell, ".pv-search kbd");
    assert.equal(px(declaration(kbd.body, "font-size")), 12);
});
