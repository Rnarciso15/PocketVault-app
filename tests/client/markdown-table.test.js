// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { classifyLine } from "../../src/PocketVault.Web/Client/ui/markdown-model.js";
import {
    MAX_TABLE_COLUMNS, alignColumn, deleteColumn, deleteRow, detectTables, insertColumn, insertRow, insertTable, moveCell, splitRow, tableAt, tableEnter
} from "../../src/PocketVault.Web/Client/ui/markdown-table.js";

// Tabelas GFM editáveis: deteção conservadora e operações puras sobre o texto. Dados sintéticos.

const kindsOf = lines => { let fence = null; return lines.map(line => { const result = classifyLine(line, fence); fence = result.fence; return result.block.kind; }); };
const detect = markdown => { const lines = markdown.split("\n"); return detectTables(lines, kindsOf(lines)); };
const at = (value, caret, end = caret) => ({ value, selectionStart: caret, selectionEnd: end });
const selected = state => state.value.slice(state.selectionStart, state.selectionEnd);

test("splitRow: barras exteriores opcionais, barras escapadas ficam na célula, intervalos de conteúdo aparados", () => {
    const row = "| a | b\\|c |  |";
    const cells = splitRow(row);
    assert.deepEqual(cells.map(cell => row.slice(cell.cs, cell.ce)), ["a", "b\\|c", ""]);
    assert.deepEqual(splitRow("x|y").map(cell => "x|y".slice(cell.cs, cell.ce)), ["x", "y"]);
    assert.equal(splitRow("sem barras"), null);
    const empty = splitRow("|  |")[0];
    assert.equal(empty.cs, empty.ce, "célula vazia: intervalo vazio entre os espaços");
    assert.equal(empty.cs, 2);
});

test("detectTables: cabeçalho + alinhamento + linhas com o mesmo número de colunas", () => {
    const info = detect("antes\n| A | B |\n| :-- | --: |\n| 1 | 2 |\n| 3 | 4 |\ndepois");
    assert.equal(info[0], null);
    assert.deepEqual(info.slice(1, 5).map(item => item?.role), ["head", "delim", "body", "body"]);
    assert.deepEqual(info[1].align, ["left", "right"]);
    assert.equal(info[1].cols, 2);
    assert.equal(info[4].last, true);
    assert.equal(info[5], null, "uma linha sem barras termina a tabela");
});

test("detectTables: tabelas malformadas ficam texto cru", () => {
    for (const markdown of [
        "| A | B |\n| --- |\n| 1 | 2 |", "| A | B |\n| --- | --- |\n| 1 | 2 | 3 |", "| A | B |\n| -- x | --- |", "| A |\n| 1 |",
        "```\n| A | B |\n| --- | --- |\n```", `|${" c |".repeat(MAX_TABLE_COLUMNS + 1)}\n|${" --- |".repeat(MAX_TABLE_COLUMNS + 1)}`, "- | A | B |\n| --- | --- |"
    ]) assert.ok(detect(markdown).every(item => item === null), markdown);
});

test("moveCell: Tab seleciona o conteúdo da célula seguinte, salta a linha de alinhamento e Shift+Tab recua", () => {
    const value = "| A | B |\n| --- | --- |\n| um | dois |";
    let state = moveCell(at(value, 2), false);
    assert.equal(selected(state), "B");
    state = moveCell(state, false);
    assert.equal(selected(state), "um");
    state = moveCell(state, true);
    assert.equal(selected(state), "B");
    assert.equal(moveCell(at(value, 2), true), null, "Shift+Tab na primeira célula deixa o foco sair");
    assert.equal(moveCell(at("texto", 1), false), null);
});

test("moveCell: Tab na última célula acrescenta uma linha vazia e põe o cursor na primeira célula", () => {
    const value = "| A | B |\n| --- | --- |\n| 1 | 2 |";
    const state = moveCell(at(value, value.length - 2), false);
    assert.equal(state.value, value + "\n|  |  |");
    assert.equal(state.selectionStart, value.length + 3);
    assert.equal(state.selectionStart, state.selectionEnd);
});

test("tableEnter: Enter vai para a mesma coluna na linha seguinte; na última linha sai da tabela", () => {
    const value = "| A | B |\n| --- | --- |\n| 1 | 2 |\nfim";
    const down = tableEnter(at(value, 6));
    assert.equal(selected(down), "2");
    const out = tableEnter(at(value, value.indexOf("2")));
    assert.equal(out.value, "| A | B |\n| --- | --- |\n| 1 | 2 |\n\nfim");
    assert.equal(out.selectionStart, value.indexOf("fim"));
    assert.equal(tableEnter(at("x", 0)), null);
});

test("inserir e remover linhas só toca na linha em causa (o resto fica byte a byte)", () => {
    const value = "|A|B|\n|:-|-:|\n|1|2|";
    const below = insertRow(at(value, value.length - 1), true);
    assert.equal(below.value, "|A|B|\n|:-|-:|\n|1|2|\n|  |  |");
    const above = insertRow(at(value, value.length - 1), false);
    assert.equal(above.value, "|A|B|\n|:-|-:|\n|  |  |\n|1|2|");
    assert.equal(insertRow(at(value, 1), false), null, "não há linha acima do cabeçalho");
    assert.equal(deleteRow(at(below.value, below.value.length - 2)).value, value);
    assert.equal(deleteRow(at(value, 1)), null, "o cabeçalho não se remove");
});

test("colunas: inserir, remover e alinhar reescrevem a tabela em forma normalizada preservando o conteúdo", () => {
    const value = "| A | **B** |\n| --- | :-: |\n| 1 | `2` |";
    const right = insertColumn(at(value, 2), true);
    assert.equal(right.value, "| A |  | **B** |\n| --- | --- | :---: |\n| 1 |  | `2` |");
    assert.equal(right.selectionStart, right.value.indexOf("|  |") + 2);
    const left = insertColumn(at(value, 2), false);
    assert.equal(left.value, "|  | A | **B** |\n| --- | --- | :---: |\n|  | 1 | `2` |");
    assert.equal(deleteColumn(at(value, 2)).value, "| **B** |\n| :---: |\n| `2` |");
    assert.equal(deleteColumn(at("| A |\n| --- |\n| 1 |\nfim", 2)).value, "fim", "remover a única coluna remove a tabela");
    const aligned = alignColumn(at(value, value.indexOf("1")), "right");
    assert.equal(aligned.value, "| A | **B** |\n| ---: | :-: |\n| 1 | `2` |", "alinhar só reescreve a linha de alinhamento");
    assert.equal(alignColumn(at(value, 2), "none").value, "| A | **B** |\n| --- | :-: |\n| 1 | `2` |");
});

test("insertTable cria uma tabela 3×3 isolada por linhas em branco, com o primeiro cabeçalho selecionado", () => {
    const state = insertTable(at("antes", 5));
    assert.equal(state.value, "antes\n\n| Coluna 1 | Coluna 2 | Coluna 3 |\n| --- | --- | --- |\n|  |  |  |\n|  |  |  |\n");
    assert.equal(selected(state), "Coluna 1");
    assert.ok(detect(state.value).some(item => item?.role === "head"));
});

test("tableAt descreve a tabela, a linha e a coluna do cursor", () => {
    const value = "x\n\n| A | B |\n| --- | --- |\n| 1 | 2 |";
    const table = tableAt(value, value.indexOf("2"));
    assert.equal(table.cols, 2);
    assert.equal(table.row, 2);
    assert.equal(table.col, 1);
    assert.equal(tableAt(value, 0), null);
});
