// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

// Contrato entre o markup de Vault.razor e o coordenador de vault-page.js.
// `elementsFor` declara cada gancho com required("..."): se um desaparecer do markup a página falha ao arrancar,
// por isso este teste falha antes disso. Serve de rede de segurança para reorganizar os ecrãs de entrada.

const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const page = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");

const escapeRegex = text => text.replace(/[.*+?^$()|[\]\\{}]/g, "\\$&");

function requiredSelectors() {
    const start = page.indexOf("function elementsFor(root)");
    assert.ok(start > 0, "elementsFor não encontrada em vault-page.js");
    // Até ao fim da função: a primeira linha só com "}" na coluna 0 depois do início.
    const end = page.indexOf("\n}\n", start);
    const body = page.slice(start, end);
    return [...body.matchAll(/required\(\s*(["`])((?:\\.|(?!\1).)*)\1\s*\)/g)].map(match => match[2]);
}

/** true se o markup tem o gancho, false se não tem, null se o formato do seletor não é suportado. */
function markupHas(selector) {
    // Formatos usados em elementsFor: [attr], [attr=valor], [attr="valor"] e .classe.
    const klass = selector.match(/^\.([A-Za-z][\w-]*)$/);
    if (klass) return new RegExp('class="[^"]*\\b' + klass[1] + '\\b[^"]*"').test(razor);
    const attribute = selector.match(/^\[([a-z][a-z0-9-]*)(?:=("?)([^\]"]*)\2)?\]$/i);
    if (!attribute) return null;
    const [, name, , value] = attribute;
    const pattern = value === undefined
        ? new RegExp("\\s" + name + "(?=[\\s=>/])")
        : new RegExp("\\s" + name + '=("?)' + escapeRegex(value) + "\\1(?=[\\s>/])");
    return pattern.test(razor);
}

test("o contrato de ganchos lê pelo menos os ecrãs de entrada e de desbloqueio", () => {
    const selectors = requiredSelectors();
    assert.ok(selectors.length > 100, `só ${selectors.length} ganchos lidos; o teste deixou de ver elementsFor`);
    for (const expected of ["[data-vault-signin]", "[data-vault-login-password]", "[data-vault-register]", "[data-vault-locked]"]) {
        assert.ok(selectors.includes(expected), `${expected} deixou de ser obrigatório em elementsFor`);
    }
});

test("cada gancho obrigatório de vault-page.js existe em Vault.razor", () => {
    const selectors = requiredSelectors().filter(selector => !selector.includes("${"));
    const unsupported = selectors.filter(selector => markupHas(selector) === null);
    assert.deepEqual(unsupported, [], `Formatos de seletor não suportados pelo teste: ${unsupported.join(", ")}`);
    const missing = selectors.filter(selector => markupHas(selector) === false);
    assert.deepEqual(missing, [], `Faltam em Vault.razor: ${missing.join(", ")}`);
});

test("os cinco destinos de navegação do cofre existem no markup", () => {
    for (const key of ["entries", "favorites", "folders", "notes", "documents"]) {
        assert.equal(markupHas(`[data-vault-nav=${key}]`), true, `data-vault-nav=${key} em falta`);
    }
});
