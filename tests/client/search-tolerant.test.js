// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { findMatch, matchesAny, normalizeTerm, rank } from "../../src/PocketVault.Web/Client/ui/search.js";

// Postel (18): a pesquisa aceita maiúsculas e acentos diferentes dos escritos; o que se mostra e o que se guarda não muda.

const entries = names => names.map(name => ({ name }));
const options = { primary: item => item.name };
const found = (items, term) => rank(items, normalizeTerm(term), options).map(item => item.name);

test("«cafe» acha «Café», «CAFÉ» acha «cafe» e «ação» acha «acao»", () => {
    assert.deepEqual(found(entries(["Café Central", "Banco"]), "cafe"), ["Café Central"]);
    assert.deepEqual(found(entries(["cafe", "Banco"]), "CAFÉ"), ["cafe"]);
    assert.deepEqual(found(entries(["acao", "Ação"]), "ação"), ["acao", "Ação"]);
    assert.deepEqual(found(entries(["Ação"]), "ACAO"), ["Ação"]);
    assert.equal(matchesAny(["Pão de Açúcar"], normalizeTerm("pao de acucar")), true);
});

test("acentos compostos (NFC) e decompostos (NFD) são equivalentes nos dois lados", () => {
    assert.deepEqual(found(entries(["Café"]), "café"), ["Café"]);
    assert.deepEqual(found(entries(["Café"]), "café"), ["Café"]);
});

test("a ordem de rank é preservada: começa por, contém, outros campos, cada um pela ordem de entrada", () => {
    const items = [
        { name: "Domínio", other: "atlas" },
        { name: "Banco Atlas" },
        { name: "Átlas" },
        { name: "Correio", other: "ATLÁS" },
        { name: "Atlas" }
    ];
    const ordered = rank(items, normalizeTerm("atlas"), { primary: item => item.name, secondary: item => [item.other] }).map(item => item.name);
    assert.deepEqual(ordered, ["Átlas", "Atlas", "Banco Atlas", "Domínio", "Correio"]);
});

test("o termo vazio mantém tudo, em cópia, e nada encontrado é lista vazia", () => {
    const items = entries(["b", "a"]);
    assert.deepEqual(rank(items, "", options), items);
    assert.notEqual(rank(items, "", options), items);
    assert.deepEqual(rank(items, normalizeTerm("zzz"), options), []);
});

test("normalizeTerm: apara, ignora maiúsculas e acentos e continua a devolver \"\" para o que não é texto", () => {
    assert.equal(normalizeTerm("  GitHub "), "github");
    assert.equal(normalizeTerm("  CAFÉ "), "cafe");
    assert.equal(normalizeTerm(42), "");
    assert.equal(normalizeTerm(null), "");
});

test("só a combinação de marcas latinas é ignorada: outros alfabetos mantêm os seus sinais", () => {
    assert.equal(normalizeTerm("हिन्दी"), "हिन्दी");
    assert.equal(rank(entries(["का", "कि"]), normalizeTerm("का"), options).length, 1);
});

test("findMatch mapeia deslocamentos para o texto original", () => {
    assert.deepEqual(findMatch("GitHub", "hub"), [3, 6]);
    assert.deepEqual(findMatch("Café Central", "cafe"), [0, 4]);
    assert.deepEqual(findMatch("Banco Atlântico", "atlan"), [6, 11]);
    assert.deepEqual(findMatch("Ação", "ACAO"), [0, 4]);
    assert.equal(findMatch("GitHub", "xyz"), null);
    assert.equal(findMatch("GitHub", ""), null);
    assert.equal(findMatch(undefined, "a"), null);
});

test("findMatch com texto decomposto inclui a marca combinante no intervalo", () => {
    const text = "Café Central"; // 12 unidades, «é» ocupa duas
    assert.deepEqual(findMatch(text, "cafe"), [0, 5]);
    assert.deepEqual(findMatch(text, "central"), [6, 13]);
    const [start, end] = findMatch(text, "central");
    assert.equal(text.slice(start, end), "Central");
});

test("findMatch: uma letra que muda de comprimento ao minusculizar já não impede a marcação, e o intervalo é o certo", () => {
    const [start, end] = findMatch("İstanbul", "stan");
    assert.equal("İstanbul".slice(start, end), "stan");
    const [from, to] = findMatch("Straße Norte", "norte");
    assert.equal("Straße Norte".slice(from, to), "Norte");
});

test("findMatch: pares substitutos (emoji) não são cortados ao meio", () => {
    const text = "😀 Café";
    const [start, end] = findMatch(text, "cafe");
    assert.equal(text.slice(start, end), "Café");
});

test("findMatch devolve sempre um intervalo cujo texto, uma vez normalizado, contém o termo", () => {
    const texts = ["Crédito Agrícola", "NAÏVE café", "Zoë's Bank", "Ünïcödé", "Çaré"];
    for (const text of texts) {
        for (const term of ["e", "a", "i", "c", "ö", "ar", "bank", "cre"]) {
            const hit = findMatch(text, term);
            if (hit === null) continue;
            assert.ok(hit[0] >= 0 && hit[1] <= text.length && hit[0] < hit[1], `${text}/${term}`);
            assert.ok(normalizeTerm(text.slice(hit[0], hit[1])).includes(normalizeTerm(term)), `${text}/${term}`);
        }
    }
});

test("nenhum campo de segredo é pesquisado: as listas do cofre nunca passam passwords, notas ou chaves a rank", () => {
    const page = readFileSync(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    const calls = [];
    for (let at = page.indexOf("rank("); at >= 0; at = page.indexOf("rank(", at + 1)) {
        let depth = 0;
        let end = at;
        for (; end < page.length; end++) {
            if (page[end] === "(") depth++;
            else if (page[end] === ")" && --depth === 0) break;
        }
        calls.push(page.slice(at, end + 1));
    }
    assert.ok(calls.length >= 5, "as cinco listas pesquisáveis");
    for (const call of calls) assert.doesNotMatch(call, /password|secret|\.notes|recovery|totp|key/i, call);
    const source = readFileSync(new URL("../../src/PocketVault.Web/Client/ui/search.js", import.meta.url), "utf8");
    assert.doesNotMatch(source, /document\.|window\.|fetch\(|localStorage|\bimport\b/);
});
