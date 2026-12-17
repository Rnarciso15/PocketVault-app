// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import {
    applyInputRules, blockStateAt, deleteMarkerBackspace, indentLines, insertCodeBlock, insertLink, insertRule, isInlineActive,
    pasteText, setHeading, smartEnter, toggleBlock, toggleInline, toggleTaskAt
} from "../../src/PocketVault.Web/Client/ui/markdown-editing.js";

// Notação dos testes: «…» é a seleção; ¦ é o cursor (seleção vazia). Texto sintético com LF.
function at(text) {
    const range = /«([^»]*)»/.exec(text);
    if (range) {
        const value = text.replace(/[«»]/g, "");
        return { value, selectionStart: range.index, selectionEnd: range.index + range[1].length };
    }
    const caret = text.indexOf("¦");
    assert.ok(caret >= 0, "falta ¦ ou «»");
    return { value: text.replace("¦", ""), selectionStart: caret, selectionEnd: caret };
}
function show(state) {
    assert.ok(state, "o resultado não devia ser null");
    const { value, selectionStart: start, selectionEnd: end } = state;
    return start === end ? value.slice(0, start) + "¦" + value.slice(start) : value.slice(0, start) + "«" + value.slice(start, end) + "»" + value.slice(end);
}

// --- Alternar em linha ---------------------------------------------------------------------------------------------

test("negrito: embrulha a seleção e desembrulha ao repetir", () => {
    assert.equal(show(toggleInline(at("um «dois» três"), "**")), "um **«dois»** três");
    assert.equal(show(toggleInline(at("um **«dois»** três"), "**")), "um «dois» três");
    assert.equal(show(toggleInline(at("um «**dois**» três"), "**")), "um «dois» três");
});

test("sem seleção atua na palavra sob o cursor e mantém o cursor", () => {
    assert.equal(show(toggleInline(at("um do¦is três"), "**")), "um **do¦is** três");
    assert.equal(show(toggleInline(at("um **do¦is** três"), "**")), "um do¦is três");
    assert.equal(show(toggleInline(at("um dois¦ três"), "*")), "um *dois¦* três");
});

test("sem palavra sob o cursor insere o par de marcadores com o cursor no meio", () => {
    assert.equal(show(toggleInline(at("um ¦ dois"), "**")), "um **¦** dois");
    assert.equal(show(toggleInline(at("¦"), "`")), "`¦`");
    assert.equal(show(toggleInline(at("linha\n¦\nlinha"), "~~")), "linha\n~~¦~~\nlinha");
});

test("itálico e negrito convivem: *** conta como os dois e cada um sai sem estragar o outro", () => {
    assert.equal(show(toggleInline(at("**«x»**"), "*")), "***«x»***");
    assert.equal(show(toggleInline(at("***«x»***"), "*")), "**«x»**");
    assert.equal(show(toggleInline(at("***«x»***"), "**")), "*«x»*");
    assert.equal(show(toggleInline(at("*«x»*"), "**")), "***«x»***");
    assert.equal(isInlineActive(at("**«x»**"), "*"), false);
    assert.equal(isInlineActive(at("**«x»**"), "**"), true);
    assert.equal(isInlineActive(at("***«x»***"), "*"), true);
});

test("riscado e código em linha alternam", () => {
    assert.equal(show(toggleInline(at("«x»"), "~~")), "~~«x»~~");
    assert.equal(show(toggleInline(at("~~«x»~~"), "~~")), "«x»");
    assert.equal(show(toggleInline(at("a «x» b"), "`")), "a `«x»` b");
    assert.equal(show(toggleInline(at("a `«x»` b"), "`")), "a «x» b");
    assert.equal(isInlineActive(at("a `x¦` b"), "`"), true);
    assert.equal(isInlineActive(at("a x¦ b"), "`"), false);
});

test("espaços nas pontas da seleção ficam de fora do marcador", () => {
    assert.equal(show(toggleInline(at("a« dois »b"), "**")), "a **«dois»** b");
});

test("seleção em várias linhas: cada linha é embrulhada à parte e linhas vazias ficam intactas", () => {
    assert.equal(show(toggleInline(at("«um\n\ndois»"), "**")), "**«um**\n\n**dois»**");
    const twice = toggleInline(toggleInline(at("«um\n\ndois»"), "**"), "**");
    assert.equal(twice.value, "um\n\ndois");
});

test("Unicode, emoji e CRLF residual não partem o alternar", () => {
    assert.equal(show(toggleInline(at("🙂 «olá»"), "**")), "🙂 **«olá»**");
    assert.equal(show(toggleInline(at("日本¦語 x"), "**")), "**日本¦語** x");
    assert.equal(show(toggleInline(at("fim da «linha»\r\nseguinte"), "*")), "fim da *«linha»*\r\nseguinte");
    assert.equal(show(toggleInline(at("«a🙂»"), "~~")), "~~«a🙂»~~");
});

test("fim de ficheiro e início de ficheiro", () => {
    assert.equal(show(toggleInline(at("«x»"), "**")), "**«x»**");
    assert.equal(show(toggleInline(at("fim «x»"), "`")), "fim `«x»`");
});

// --- Títulos, listas e citações ------------------------------------------------------------------------------------

test("título: aplica, troca de nível e remove", () => {
    assert.equal(show(setHeading(at("tex¦to"), 1)), "# tex¦to");
    assert.equal(setHeading(at("texto¦"), 2).value, "## texto");
    assert.equal(setHeading(at("## texto¦"), 3).value, "### texto");
    assert.equal(setHeading(at("### texto¦"), 3).value, "texto");
    assert.equal(setHeading(at("0"+"¦"), 1).value, "# 0");
});

test("título aplica-se a todas as linhas selecionadas, salta linhas vazias e mantém a citação", () => {
    assert.equal(setHeading(at("«um\n\ndois»"), 2).value, "## um\n\n## dois");
    assert.equal(setHeading(at("«## um\n## dois»"), 2).value, "um\ndois");
    assert.equal(setHeading(at("«## um\n### dois»"), 2).value, "## um\n## dois");
    assert.equal(setHeading(at("> citado¦"), 1).value, "> # citado");
    assert.equal(setHeading(at("- item¦"), 1).value, "# item");
    assert.equal(setHeading(at("¦"), 1).value, "# ");
});

test("lista com pontos: aplica, remove e troca de tipo", () => {
    assert.equal(toggleBlock(at("«um\ndois»"), "bullet").value, "- um\n- dois");
    assert.equal(toggleBlock(at("«- um\n- dois»"), "bullet").value, "um\ndois");
    assert.equal(toggleBlock(at("«- um\ndois»"), "bullet").value, "- um\n- dois");
    assert.equal(toggleBlock(at("«1. um\n2. dois»"), "bullet").value, "- um\n- dois");
    assert.equal(toggleBlock(at("«- [x] um»"), "bullet").value, "- um");
    assert.equal(toggleBlock(at("# título¦"), "bullet").value, "- título");
    assert.equal(toggleBlock(at("«um\n\ndois»"), "bullet").value, "- um\n\n- dois");
    assert.equal(toggleBlock(at("¦"), "bullet").value, "- ");
});

test("lista numerada numera por ordem, respeita a indentação e remove", () => {
    assert.equal(toggleBlock(at("«um\ndois\ntrês»"), "ordered").value, "1. um\n2. dois\n3. três");
    assert.equal(toggleBlock(at("«4. um\n5. dois»"), "ordered").value, "um\ndois");
    assert.equal(toggleBlock(at("«- um\n  - sub\n- dois»"), "ordered").value, "1. um\n  1. sub\n2. dois");
    assert.equal(toggleBlock(at("«- [ ] a\n- [x] b»"), "ordered").value, "1. a\n2. b");
});

test("lista de tarefas: aplica, remove e converte", () => {
    assert.equal(toggleBlock(at("«um\ndois»"), "task").value, "- [ ] um\n- [ ] dois");
    assert.equal(toggleBlock(at("«- [ ] um\n- [x] dois»"), "task").value, "um\ndois");
    assert.equal(toggleBlock(at("«- um\n* dois»"), "task").value, "- [ ] um\n- [ ] dois");
    assert.equal(toggleBlock(at("  - nivel¦"), "task").value, "  - [ ] nivel");
});

test("citação: aplica, aprofunda só as que faltam e remove um nível", () => {
    assert.equal(toggleBlock(at("«um\ndois»"), "quote").value, "> um\n> dois");
    assert.equal(toggleBlock(at("«> um\n> dois»"), "quote").value, "um\ndois");
    assert.equal(toggleBlock(at("«> um\ndois»"), "quote").value, "> um\n> dois");
    assert.equal(toggleBlock(at("«> > fundo»"), "quote").value, "> fundo");
    assert.equal(toggleBlock(at("- item¦"), "quote").value, "> - item");
    assert.equal(toggleBlock(at("«um\n\ndois»"), "quote").value, "> um\n\n> dois");
});

test("os comandos de bloco mantêm a seleção a cobrir as linhas alteradas", () => {
    const result = toggleBlock(at("antes\n«um\ndois»\ndepois"), "bullet");
    assert.equal(show(result), "antes\n«- um\n- dois»\ndepois");
    assert.equal(show(toggleBlock(at("um¦"), "quote")), "> um¦");
});

test("blockStateAt resume o que a barra deve mostrar como ativo", () => {
    assert.deepEqual(blockStateAt(at("## x¦")), { heading: 2, list: null, quote: false });
    assert.deepEqual(blockStateAt(at("> - [ ] x¦")), { heading: 0, list: "task", quote: true });
    assert.deepEqual(blockStateAt(at("«1. a\n2. b»")), { heading: 0, list: "ordered", quote: false });
    assert.deepEqual(blockStateAt(at("«1. a\nb»")), { heading: 0, list: null, quote: false });
    assert.deepEqual(blockStateAt(at("```\n# x¦\n```")), { heading: 0, list: null, quote: false });
});

// --- Enter inteligente ---------------------------------------------------------------------------------------------

test("Enter continua listas com pontos, mantendo o marcador e a indentação", () => {
    assert.equal(show(smartEnter(at("- um¦"))), "- um\n- ¦");
    assert.equal(show(smartEnter(at("* um¦"))), "* um\n* ¦");
    assert.equal(show(smartEnter(at("  - sub¦"))), "  - sub\n  - ¦");
});

test("Enter numa lista numerada numera e renumera os seguintes", () => {
    assert.equal(show(smartEnter(at("1. um¦"))), "1. um\n2. ¦");
    assert.equal(show(smartEnter(at("1. um¦\n2. dois\n3. três"))), "1. um\n2. ¦\n3. dois\n4. três");
    assert.equal(show(smartEnter(at("1. um¦\n  1. sub\n2. dois\n\n7. outra"))), "1. um\n2. ¦\n  1. sub\n3. dois\n\n7. outra");
    assert.equal(show(smartEnter(at("9. nove¦"))), "9. nove\n10. ¦");
});

test("Enter numa tarefa cria uma tarefa por concluir; numa citação continua a citação", () => {
    assert.equal(show(smartEnter(at("- [x] feito¦"))), "- [x] feito\n- [ ] ¦");
    assert.equal(show(smartEnter(at("> citado¦"))), "> citado\n> ¦");
    assert.equal(show(smartEnter(at("> > fundo¦"))), "> > fundo\n> > ¦");
    assert.equal(show(smartEnter(at("> - item¦"))), "> - item\n> - ¦");
});

test("Enter no meio do item parte-o e leva o resto para o item novo", () => {
    assert.equal(show(smartEnter(at("- um¦dois"))), "- um\n- ¦dois");
    assert.equal(show(smartEnter(at("1. a«bc»d"))), "1. a\n2. ¦d");
});

test("Enter num item vazio termina a lista (ou sai um nível)", () => {
    assert.equal(show(smartEnter(at("- um\n- ¦"))), "- um\n¦");
    assert.equal(show(smartEnter(at("1. um\n2. ¦"))), "1. um\n¦");
    assert.equal(show(smartEnter(at("- [ ] ¦"))), "¦");
    assert.equal(show(smartEnter(at("> ¦"))), "¦");
    assert.equal(show(smartEnter(at("- um\n  - ¦"))), "- um\n- ¦");
    assert.equal(show(smartEnter(at("> - ¦"))), "> ¦");
});

test("Enter fora de listas insere só uma quebra; títulos não se repetem", () => {
    assert.equal(show(smartEnter(at("texto¦"))), "texto\n¦");
    assert.equal(show(smartEnter(at("# título¦"))), "# título\n¦");
    assert.equal(show(smartEnter(at("a«b»c"))), "a\n¦c");
    assert.equal(show(smartEnter(at("¦"))), "\n¦");
    assert.equal(show(smartEnter(at("- ¦item"))), "- \n- ¦item");
});

test("Enter dentro de um bloco de código não continua listas", () => {
    assert.equal(show(smartEnter(at("```\n- x¦\n```"))), "```\n- x\n¦\n```");
});

test("Enter numa cerca de abertura sem fecho cria o bloco; com fecho é uma quebra normal", () => {
    assert.equal(show(smartEnter(at("```csharp¦"))), "```csharp\n¦\n```");
    assert.equal(show(smartEnter(at("texto\n```¦\nresto"))), "texto\n```\n¦\n```\nresto");
    assert.equal(show(smartEnter(at("```js¦\nx\n```"))), "```js\n¦\nx\n```");
    assert.equal(show(smartEnter(at("~~~¦"))), "~~~\n¦\n~~~");
});

test("Enter respeita Unicode e emoji", () => {
    assert.equal(show(smartEnter(at("- 🙂 olá¦"))), "- 🙂 olá\n- ¦");
});

// --- Tab ---------------------------------------------------------------------------------------------------------------

test("Tab indenta itens de lista e Shift+Tab desindenta; fora de listas devolve null (o foco anda)", () => {
    assert.equal(show(indentLines(at("- um¦"), false)), "  - um¦");
    assert.equal(show(indentLines(at("1. um¦"), false)), "   1. um¦");
    assert.equal(show(indentLines(at("  - um¦"), true)), "- um¦");
    assert.equal(indentLines(at("texto¦"), false), null);
    assert.equal(indentLines(at("# título¦"), false), null);
    assert.equal(indentLines(at("texto¦"), true), null);
    assert.equal(indentLines(at("- um¦"), true), null, "Shift+Tab num item sem indentação não é capturado");
});

test("Tab em várias linhas só mexe nos itens de lista", () => {
    assert.equal(show(indentLines(at("«- a\ntexto\n- b»"), false)), "«  - a\ntexto\n  - b»");
    assert.equal(show(indentLines(at("«  - a\n    - b»"), true)), "«- a\n  - b»");
});

test("Tab tem um limite de profundidade (devolve null e o foco anda)", () => {
    let state = at("- x¦");
    for (let index = 0; index < 6; index++) state = indentLines(state, false);
    assert.equal(state.value, " ".repeat(12) + "- x");
    assert.equal(indentLines(state, false), null);
});

test("Tab dentro de um bloco de código não é capturado", () => {
    assert.equal(indentLines(at("```\n- x¦\n```"), false), null);
});

// --- Backspace sobre o marcador ---------------------------------------------------------------------------------------

test("Backspace logo a seguir ao marcador remove o marcador inteiro (ou sai um nível)", () => {
    assert.equal(show(deleteMarkerBackspace(at("- ¦texto"))), "¦texto");
    assert.equal(show(deleteMarkerBackspace(at("## ¦texto"))), "¦texto");
    assert.equal(show(deleteMarkerBackspace(at("> ¦texto"))), "¦texto");
    assert.equal(show(deleteMarkerBackspace(at("- [ ] ¦texto"))), "¦texto");
    assert.equal(show(deleteMarkerBackspace(at("  - ¦texto"))), "- ¦texto");
    assert.equal(deleteMarkerBackspace(at("- t¦exto")), null);
    assert.equal(deleteMarkerBackspace(at("«- »texto")), null);
    assert.equal(deleteMarkerBackspace(at("texto¦")), null);
});

// --- Colar ------------------------------------------------------------------------------------------------------------------

test("colar um URL sobre texto selecionado cria a ligação", () => {
    assert.equal(show(pasteText(at("ver «a página» agora"), "https://exemplo.test/x")), "ver [a página](https://exemplo.test/x)¦ agora");
    assert.equal(show(pasteText(at("«mail»"), " mailto:a@exemplo.test\n")), "[mail](mailto:a@exemplo.test)¦");
});

test("colar noutros casos entra como texto simples, sem mexer em URL perigosos nem em seleção vazia", () => {
    assert.equal(show(pasteText(at("a¦b"), "https://exemplo.test")), "ahttps://exemplo.test¦b");
    assert.equal(show(pasteText(at("«x»"), "javascript:alert(1)")), "javascript:alert(1)¦");
    assert.equal(show(pasteText(at("«x»"), "https://a.test dois")), "https://a.test dois¦");
    assert.equal(show(pasteText(at("«x\ny»"), "https://a.test")), "https://a.test¦");
    assert.equal(show(pasteText(at("«x»"), "<b onclick=alert(1)>ola</b>")), "<b onclick=alert(1)>ola</b>¦");
    assert.equal(show(pasteText(at("a¦"), "um\r\ndois\rtrês")), "aum\ndois\ntrês¦");
    assert.equal(show(pasteText(at("a¦"), "")), "a¦");
});

// --- Inserções -------------------------------------------------------------------------------------------------------------

test("bloco de código: sem seleção cria um bloco vazio; com seleção embrulha-a", () => {
    assert.equal(show(insertCodeBlock(at("¦"), "text")), "```text\n¦\n```");
    assert.equal(show(insertCodeBlock(at("antes «x = 1» depois"), "csharp")), "antes \n```csharp\n«x = 1»\n```\n depois");
    assert.equal(show(insertCodeBlock(at("«x = 1»"), "sql")), "```sql\n«x = 1»\n```");
    assert.equal(show(insertCodeBlock(at("linha\n¦"), "json")), "linha\n```json\n¦\n```");
    assert.equal(show(insertCodeBlock(at("a¦"), "evil```x")), "a\n```text\n¦\n```");
});

test("linha horizontal fica numa linha própria, separada do parágrafo anterior", () => {
    assert.equal(show(insertRule(at("¦"))), "---\n¦");
    assert.equal(show(insertRule(at("texto¦"))), "texto\n\n---\n¦");
    assert.equal(show(insertRule(at("texto\n¦"))), "texto\n\n---\n¦");
    assert.equal(show(insertRule(at("a\n\n¦b"))), "a\n\n---\n¦b");
});

test("ligação: insere, converte URL selecionado e desfaz ao repetir", () => {
    assert.equal(show(insertLink(at("¦"))), "[«texto»](https://)");
    assert.equal(show(insertLink(at("ver «a página»"))), "ver [a página](«https://»)");
    assert.equal(show(insertLink(at("ver «https://exemplo.test»"))), "ver [«ligação»](https://exemplo.test)");
    assert.equal(show(insertLink(at("ver [a pág¦ina](https://exemplo.test) já"))), "ver a pág¦ina já");
    assert.equal(show(insertLink(at("[«a»](https://exemplo.test)"))), "«a»");
});

test("tarefa: alternar [ ] e [x] por número de linha", () => {
    assert.equal(toggleTaskAt("- [ ] a\n- [x] b", 0), "- [x] a\n- [x] b");
    assert.equal(toggleTaskAt("- [ ] a\n- [x] b", 1), "- [ ] a\n- [ ] b");
    assert.equal(toggleTaskAt("a\r\n  - [X] b\r\nc", 1), "a\r\n  - [ ] b\r\nc");
    assert.equal(toggleTaskAt("- a", 0), null);
    assert.equal(toggleTaskAt("- [ ] a", 5), null);
    assert.equal(toggleTaskAt("```\n- [ ] a\n```", 1), null, "dentro de código não é tarefa");
});

test("regra de entrada: «[] » no início da linha passa a tarefa", () => {
    assert.equal(show(applyInputRules(at("[] ¦"))), "- [ ] ¦");
    assert.equal(show(applyInputRules(at("[ ] ¦"))), "- [ ] ¦");
    assert.equal(show(applyInputRules(at("  [] ¦"))), "  - [ ] ¦");
    assert.equal(applyInputRules(at("a [] ¦")), null);
    assert.equal(applyInputRules(at("[]¦")), null);
    assert.equal(applyInputRules(at("```\n[] ¦\n```")), null);
});

test("nada devolve estados fora do texto", () => {
    const hostile = ["", "\n", "🙂", "**", "- ", "```", "> > >", "1. ", "[](", "\r\n", "\u0000"];
    for (const value of hostile) for (let start = 0; start <= value.length; start++) for (let end = start; end <= value.length; end++) {
        const state = { value, selectionStart: start, selectionEnd: end };
        const results = [toggleInline(state, "**"), toggleInline(state, "*"), toggleInline(state, "`"), setHeading(state, 2), toggleBlock(state, "ordered"), toggleBlock(state, "task"),
            toggleBlock(state, "quote"), smartEnter(state), indentLines(state, false), indentLines(state, true), pasteText(state, "https://a.test"), insertCodeBlock(state, "text"), insertRule(state), insertLink(state)];
        for (const result of results.filter(Boolean)) {
            assert.ok(result.selectionStart >= 0 && result.selectionEnd >= result.selectionStart && result.selectionEnd <= result.value.length, JSON.stringify([value, start, end, result]));
        }
    }
});
