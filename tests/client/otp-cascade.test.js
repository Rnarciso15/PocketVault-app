// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Regressão da sobreposição no campo do código de seis dígitos: uma regra genérica de campo de formulário
// (`.pv-form :is(input:not([type="checkbox"]), select)`) pintava fundo, borda e padding sobre as células.
// O campo real do código tem de ganhar a cascata a QUALQUER regra genérica de input que o alcance.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";

const root = new URL("../../src/PocketVault.Web/wwwroot/", import.meta.url);
const sheets = ["app.css", ...readdirSync(new URL("css/", root)).filter(n => n.endsWith(".css") && n !== "site-footer.css").map(n => `css/${n}`)];
const read = name => readFileSync(new URL(name, root), "utf8").replace(/\r\n/g, "\n");

/// Especificidade (a, b, c) de um seletor simples; :is/:not/:has valem pelo seu argumento mais específico, :where por zero.
function specificity(selector) {
    let a = 0, b = 0, c = 0;
    const functional = /:(is|not|has|where)\(((?:[^()]|\([^()]*\))*)\)/g;
    let rest = selector.replace(functional, (_, name, inner) => {
        if (name === "where") return " ";
        const best = inner.split(",").map(part => specificity(part.trim())).sort((x, y) => cmp(y, x))[0] ?? [0, 0, 0];
        a += best[0]; b += best[1]; c += best[2];
        return " ";
    });
    rest = rest.replace(/\[[^\]]*\]/g, () => { b += 1; return " "; });
    rest = rest.replace(/#[\w-]+/g, () => { a += 1; return " "; });
    rest = rest.replace(/\.[\w-]+/g, () => { b += 1; return " "; });
    rest = rest.replace(/::[\w-]+/g, () => { c += 1; return " "; });
    rest = rest.replace(/:[\w-]+/g, () => { b += 1; return " "; });
    rest = rest.replace(/(^|[\s>+~])([a-zA-Z][\w-]*)/g, () => { c += 1; return " "; });
    return [a, b, c];
}
const cmp = (x, y) => x[0] - y[0] || x[1] - y[1] || x[2] - y[2];

/// Separa por vírgulas só ao nível zero de parênteses (:is(a, b) é um seletor, não dois).
function splitSelectors(text) {
    const parts = []; let depth = 0, current = "";
    for (const ch of text) {
        if (ch === "(") depth += 1; if (ch === ")") depth -= 1;
        if (ch === "," && depth === 0) { parts.push(current.trim()); current = ""; } else current += ch;
    }
    parts.push(current.trim());
    return parts.filter(Boolean);
}

function rules(css) {
    const stripped = css.replace(/\/\*[\s\S]*?\*\//g, "");
    return [...stripped.matchAll(/(^|\})\s*([^{}@]+)\{([^{}]*)\}/g)].map(m => ({ selectors: splitSelectors(m[2]), body: m[3] }));
}

test("o cálculo de especificidade respeita :is/:not/:where", () => {
    assert.deepEqual(specificity(".otp-code-field > input"), [0, 1, 1]);
    assert.deepEqual(specificity('.pv-form :is(input:not([type="checkbox"]), select)'), [0, 2, 1]);
    assert.deepEqual(specificity('.pv-form .otp-code-field > input:not([type="checkbox"])'), [0, 3, 1]);
    assert.deepEqual(specificity(":where(.a) input"), [0, 0, 1]);
});

test("nenhuma regra genérica de input sobrepõe o campo real do código (fundo, borda, padding, altura, sombra)", () => {
    const own = rules(read("css/signin.css")).filter(r => r.selectors.some(s => s.includes(".otp-code-field > input:not")));
    assert.ok(own.length >= 1, "falta a regra reforçada do campo do código");
    const winner = own.flatMap(r => r.selectors).filter(s => s.includes(".otp-code-field > input:not")).map(specificity).sort((x, y) => cmp(y, x))[0];

    const guarded = /\b(background(-color)?|border(-width)?|padding(-inline)?|height|box-shadow)\s*:/;
    const offenders = [];
    for (const sheet of sheets) {
        for (const rule of rules(read(sheet))) {
            if (!guarded.test(rule.body)) continue;
            for (const selector of rule.selectors) {
                // Alcança o <input> do código sem ser a própria regra do campo: termina em input/:is(input…)/[type]… e não é do próprio .otp-code-field.
                if (selector.includes(".otp-code-field")) continue;
                if (!/(^|[\s>+~])input\b|:is\(input|:is\([^)]*\binput\b/.test(selector)) continue;
                if (/input\[type="?(checkbox|radio|file|range)/.test(selector) || /\[type="?(checkbox|radio)/.test(selector) && !/:not\(/.test(selector)) continue;
                if (/:not\([^)]*(data-vault-code|data-vault-enroll-code|otp-code-field)/.test(selector)) continue;
                if (/data-(vault|account)-[\w-]+/.test(selector) && !/:not\(/.test(selector)) continue; // alvo um campo específico, não o do código
                if (cmp(specificity(selector), winner) >= 0) offenders.push(`${sheet}: ${selector} (${specificity(selector)} >= ${winner})`);
            }
        }
    }
    assert.deepEqual(offenders, []);
});

test("o campo real fica por baixo das células, que são opacas e não captam o rato", () => {
    const css = read("css/signin.css");
    const input = /\.pv-form \.otp-code-field > input:not\(\[type="checkbox"\]\),\s*\.otp-code-field > input \{([^}]*)\}/.exec(css)?.[1] ?? "";
    assert.match(input, /z-index:\s*0/);
    assert.match(input, /background:\s*transparent/);
    assert.match(input, /border:\s*0/);
    assert.match(input, /padding:\s*0/);
    const cell = /\.otp-code-field > span \{\s*position:\s*relative;([^}]*)\}/.exec(css)?.[1] ?? "";
    assert.match(cell, /z-index:\s*1/);
    assert.match(cell, /pointer-events:\s*none/);
    assert.match(cell, /background:\s*var\(--surface-1\)/);
});
