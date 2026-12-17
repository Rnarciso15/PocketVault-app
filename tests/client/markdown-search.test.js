// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { MAX_MATCHES, findMatches, replaceAll, replaceOne, visibleLines } from "../../src/PocketVault.Web/Client/ui/markdown-search.js";

// Procurar e substituir sobre o texto VISÍVEL (marcadores escondidos ignorados) com mapeamento para o Markdown guardado.

const texts = (value, matches) => matches.map(match => value.slice(match.start, match.end));

test("o texto visível exclui os marcadores de bloco, em linha, cercas e barras de tabela", () => {
    const value = "# Título **forte**\n- [ ] tarefa\n```js\nlet **x**\n```\n| a | b |\n| --- | --- |\n[lig](https://a.test) e `c`";
    assert.deepEqual(visibleLines(value).map(line => line.text), ["Título forte", "tarefa", "", "let **x**", "", "ab", "", "lig e c"]);
});

test("procura simples, sem distinguir maiúsculas por omissão, com contagem e posições no texto guardado", () => {
    const value = "Ana e ana\nbanana";
    const matches = findMatches(value, "ana");
    assert.deepEqual(texts(value, matches), ["Ana", "ana", "ana"], "sem sobreposições (como num processador de texto)");
    assert.deepEqual(texts(value, findMatches(value, "ana", { caseSensitive: true })), ["ana", "ana"]);
    assert.deepEqual(texts(value, findMatches(value, "ana", { wholeWord: true })), ["Ana", "ana"]);
    assert.deepEqual(findMatches(value, ""), []);
    assert.deepEqual(texts("Ação e AÇÃO", findMatches("Ação e AÇÃO", "ação")), ["Ação", "AÇÃO"], "Unicode sem distinguir maiúsculas");
    assert.deepEqual(texts("a.b axb", findMatches("a.b axb", "a.b")), ["a.b"], "carateres especiais são literais");
});

test("os marcadores escondidos não são encontrados e uma ocorrência pode atravessá-los (sem ser contígua)", () => {
    const value = "um **dois** três";
    assert.deepEqual(findMatches(value, "*"), []);
    const [across] = findMatches(value, "dois três");
    assert.equal(across.contiguous, false);
    assert.equal(value.slice(across.start, across.end), "dois** três");
    const [inside] = findMatches(value, "dois");
    assert.equal(inside.contiguous, true);
    assert.deepEqual(findMatches("# Título", "#"), [], "o marcador do título não conta");
    assert.deepEqual(texts("```\n# não é título\n```", findMatches("```\n# não é título\n```", "#")), ["#"], "dentro de código tudo é visível");
});

test("substituir tudo só altera ocorrências contíguas e diz quantas ficaram de fora", () => {
    const value = "**ana** e ana e an**a**";
    const matches = findMatches(value, "ana");
    assert.equal(matches.length, 3);
    const result = replaceAll(value, matches, "Rita");
    assert.equal(result.value, "**Rita** e Rita e an**a**");
    assert.equal(result.replaced, 2);
    assert.equal(result.skipped, 1);
    assert.equal(replaceAll(value, matches, "$&$1").value, "**$&$1** e $&$1 e an**a**", "a substituição é literal");
});

test("substituir uma ocorrência devolve o estado com a substituição selecionada; não contígua devolve null", () => {
    const value = "x ana y";
    const [match] = findMatches(value, "ana");
    assert.deepEqual(replaceOne(value, match, "Rui"), { value: "x Rui y", selectionStart: 2, selectionEnd: 5 });
    const [across] = findMatches("**a**na", "ana");
    assert.equal(replaceOne("**a**na", across, "x"), null);
});

test("limite de ocorrências e desempenho numa nota de 10 000 linhas", () => {
    const value = Array.from({ length: 10000 }, (_, index) => `- [ ] linha **${index}** com texto e mais texto`).join("\n");
    const started = performance.now();
    const matches = findMatches(value, "texto");
    const elapsed = performance.now() - started;
    assert.equal(matches.length, Math.min(20000, MAX_MATCHES));
    assert.ok(elapsed < 1000, `${elapsed.toFixed(0)} ms`);
    assert.equal(findMatches("a".repeat(MAX_MATCHES + 50), "a").length, MAX_MATCHES);
});

test("pesquisar texto com hífen e outros caracteres especiais não lança exceção", () => {
    const value = "uma nota a-b, (x) [y] {z} $1 ^ | \\ / + * ? .";
    for (const query of ["a-b", "-", "(x)", "[y]", "{z}", "$1", "^", "|", "\\", "/", "+", "*", "?", "."])
        assert.doesNotThrow(() => findMatches(value, query), `consulta ${query}`);
    assert.equal(texts(value, findMatches(value, "a-b")).join(), "a-b");
});
