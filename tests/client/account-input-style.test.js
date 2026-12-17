// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

// Regressão da validação visual de 2026-11-24: o estilo de «código» (monoespaçado, espaçado, centrado) aplicava-se a
// todos os campos da conta, incluindo Nome, Apelido, o email do convite e as frases de confirmação.
const css = (await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/account.css", import.meta.url), "utf8"))
    .replace(/\/\*[\s\S]*?\*\//g, "");

function block(selectorStart) {
    const match = css.match(new RegExp(`${selectorStart}\\s*\\{([^}]*)\\}`));
    assert.ok(match, `regra em falta: ${selectorStart}`);
    return match[1];
}

test("os campos de texto da conta usam a fonte da interface, alinhados ao início e sem espaçamento de letras", () => {
    const base = block("\\.account-card input:not\\(\\[type=\"checkbox\"\\]\\)");
    assert.match(base, /font-family:\s*var\(--font-ui\)/);
    assert.match(base, /text-align:\s*start/);
    assert.doesNotMatch(base, /letter-spacing/);
    assert.doesNotMatch(base, /font-mono/);
});

test("só os códigos numéricos mantêm o estilo monoespaçado e centrado", () => {
    const code = block("\\.account-card input:is\\(\\[inputmode=\"numeric\"\\],\\s*\\[autocomplete=\"one-time-code\"\\]\\):not\\(\\[type=\"checkbox\"\\]\\)");
    assert.match(code, /font-family:\s*var\(--font-mono\)/);
    assert.match(code, /letter-spacing:\s*0\.3em/);
    assert.match(code, /text-align:\s*center/);
});

test("as listas de escolha da conta têm estilo próprio com altura mínima de 44 px", () => {
    const select = block("\\.account-card select");
    // O alvo mínimo vem do token --pv-size-control (44 px, prova em account-design-system.test.js).
    assert.match(select, /min-height:\s*var\(--pv-size-control\)/);
    assert.match(select, /font-family:\s*var\(--font-ui\)/);
    assert.match(select, /font-size:\s*var\(--pv-font-size-body\)/);
});
