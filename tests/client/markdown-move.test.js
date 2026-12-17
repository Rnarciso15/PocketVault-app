// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { duplicateLines, moveBlock, moveBlockTo, renumberOrdered, unitAt } from "../../src/PocketVault.Web/Client/ui/markdown-move.js";

// Mover, reordenar e duplicar linhas/blocos (Alt+Shift+↑/↓, Ctrl+Shift+D, arrastar). Operações puras.

const at = (value, start, end = start) => ({ value, selectionStart: start, selectionEnd: end });
const caretLine = state => state.value.slice(0, state.selectionStart).split("\n").length - 1;

test("unitAt: item de lista com subitens, bloco de código inteiro, tabela inteira ou uma linha", () => {
    const lines = ["- a", "  - a1", "  - a2", "- b", "```", "x", "```", "| A |", "| --- |", "| 1 |", "texto"];
    assert.deepEqual(unitAt(lines, 0), [0, 3]);
    assert.deepEqual(unitAt(lines, 1), [1, 2]);
    assert.deepEqual(unitAt(lines, 5), [4, 7]);
    assert.deepEqual(unitAt(lines, 8), [7, 10]);
    assert.deepEqual(unitAt(lines, 10), [10, 11]);
});

test("Alt+Shift+↑/↓ move a linha e o cursor acompanha", () => {
    const down = moveBlock(at("um\ndois\ntrês", 1), 1);
    assert.equal(down.value, "dois\num\ntrês");
    assert.equal(caretLine(down), 1);
    assert.equal(down.selectionStart, 6, "mesma coluna dentro da linha movida");
    assert.equal(moveBlock(at("um\ndois", 0), -1), null, "a primeira linha não sobe");
    assert.equal(moveBlock(at("um\ndois", 4), 1), null, "a última linha não desce");
});

test("um item de lista move-se com os subitens, trocando com o irmão inteiro", () => {
    const value = "- a\n  - a1\n- b\n  - b1\n  - b2";
    const up = moveBlock(at(value, value.indexOf("b")), -1);
    assert.equal(up.value, "- b\n  - b1\n  - b2\n- a\n  - a1");
    const down = moveBlock(at(value, 1), 1);
    assert.equal(down.value, "- b\n  - b1\n  - b2\n- a\n  - a1");
});

test("um bloco de código move-se inteiro e passa por cima de outro bloco inteiro", () => {
    const value = "antes\n```\ncódigo\n```\ndepois";
    const up = moveBlock(at(value, value.indexOf("código")), -1);
    assert.equal(up.value, "```\ncódigo\n```\nantes\ndepois");
    const over = moveBlock(at(value, 0), 1);
    assert.equal(over.value, "```\ncódigo\n```\nantes\ndepois", "a linha passa o bloco inteiro");
});

test("linhas de tabela trocam só entre si; o cabeçalho move a tabela inteira", () => {
    const value = "| A |\n| --- |\n| 1 |\n| 2 |";
    assert.equal(moveBlock(at(value, value.indexOf("2")), -1).value, "| A |\n| --- |\n| 2 |\n| 1 |");
    assert.equal(moveBlock(at(value, value.indexOf("1")), -1), null, "uma linha do corpo não sobe acima do alinhamento");
    assert.equal(moveBlock(at(`x\n${value}`, 3), -1).value, `${value}\nx`);
});

test("mover renumera as listas numeradas afetadas (a partir do primeiro número)", () => {
    assert.equal(moveBlock(at("1. a\n2. b\n3. c", 0), 1).value, "1. b\n2. a\n3. c");
    assert.equal(moveBlock(at("5. a\n6. b", 0), 1).value, "5. b\n6. a");
    assert.equal(renumberOrdered("3. x\n1. y\n   7. z\n   2. w\n9. v"), "1. x\n2. y\n   2. z\n   3. w\n3. v");
});

test("Ctrl+Shift+D duplica as linhas da seleção e seleciona a cópia", () => {
    const one = duplicateLines(at("um\ndois", 1));
    assert.equal(one.value, "um\num\ndois");
    assert.equal(caretLine(one), 1);
    const many = duplicateLines(at("a\nb\nc", 0, 3));
    assert.equal(many.value, "a\nb\na\nb\nc");
    assert.equal(many.value.slice(many.selectionStart, many.selectionEnd), "a\nb");
    assert.equal(duplicateLines(at("1. a\n2. b", 0)).value, "1. a\n2. a\n3. b");
});

test("arrastar e largar: move a unidade para antes da linha de destino; dentro de si própria não faz nada", () => {
    const value = "- a\n  - a1\n- b\n- c";
    assert.equal(moveBlockTo(value, 0, 4).value, "- b\n- c\n- a\n  - a1");
    assert.equal(moveBlockTo(value, 3, 0).value, "- c\n- a\n  - a1\n- b");
    assert.equal(moveBlockTo(value, 0, 1), null);
    assert.equal(moveBlockTo(value, 0, 0), null);
});
