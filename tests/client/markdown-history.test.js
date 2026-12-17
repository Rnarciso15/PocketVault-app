// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createHistory } from "../../src/PocketVault.Web/Client/ui/markdown-history.js";

const state = (value, at = value.length, end = at) => ({ value, selectionStart: at, selectionEnd: end });

function clocked() {
    let now = 1000;
    const history = createHistory({ now: () => now });
    return { history, tick: ms => { now += ms; } };
}

test("desfazer e refazer restauram o texto e a seleção de antes e de depois", () => {
    const { history } = clocked();
    history.record(state("ab", 2), state("abc", 3), "format");
    assert.equal(history.canUndo(), true);
    assert.equal(history.canRedo(), false);
    assert.deepEqual(history.undo("abc"), state("ab", 2));
    assert.equal(history.canRedo(), true);
    assert.deepEqual(history.redo("ab"), state("abc", 3));
    assert.equal(history.undo("abc") !== null && history.undo("ab"), null, "sem mais passos devolve null");
});

test("uma operação nova depois de desfazer apaga o que havia para refazer", () => {
    const { history } = clocked();
    history.record(state("a"), state("ab"), "format");
    history.undo("ab");
    history.record(state("a"), state("ax"), "format");
    assert.equal(history.canRedo(), false);
});

test("a diferença guarda só o troço alterado e funciona com Unicode e emoji", () => {
    const { history } = clocked();
    const before = "olá 🙂 mundo";
    const after = "olá 🙂 lindo mundo";
    history.record(state(before, 7), state(after, 13), "format");
    assert.deepEqual(history.undo(after), state(before, 7));
    assert.deepEqual(history.redo(before), state(after, 13));
});

test("escrita contínua junta-se num só passo até haver uma pausa", () => {
    const { history, tick } = clocked();
    let value = "";
    for (const char of "olá") {
        history.record(state(value), state(value + char), "typing");
        value += char;
        tick(100);
    }
    assert.deepEqual(history.undo(value), state(""));
    assert.equal(history.canUndo(), false);
    history.redo("");
    tick(5000);
    history.record(state(value), state(value + "!"), "typing");
    assert.deepEqual(history.undo(value + "!"), state(value));
    assert.deepEqual(history.undo(value), state(""), "o passo anterior continua inteiro");
});

test("escrever noutro sítio ou depois de um comando de formatação abre um passo novo", () => {
    const { history } = clocked();
    history.record(state("ab", 2), state("abc", 3), "typing");
    history.record(state("abc", 0), state("xabc", 1), "typing");
    history.record(state("xabc", 4), state("xabc!", 5), "format");
    assert.deepEqual(history.undo("xabc!"), state("xabc", 4));
    assert.deepEqual(history.undo("xabc"), state("abc", 0));
    assert.deepEqual(history.undo("abc"), state("ab", 2));
});

test("apagar para trás e para a frente também se agrupa", () => {
    const { history, tick } = clocked();
    let value = "abcdef";
    for (const next of ["abcde", "abcd", "abc"]) { history.record(state(value, value.length), state(next, next.length), "delete"); value = next; tick(50); }
    assert.deepEqual(history.undo("abc"), state("abcdef", 6));
    assert.equal(history.canUndo(), false);
    history.redo("abcdef");
    history.undo("abc");
    const forward = clocked().history;
    forward.record(state("abcdef", 0), state("bcdef", 0), "delete");
    forward.record(state("bcdef", 0), state("cdef", 0), "delete");
    assert.deepEqual(forward.undo("cdef"), state("abcdef", 0));
});

test("o histórico tem limite de passos e de bytes e descarta os mais antigos", () => {
    const chain = (history, count, size) => {
        let value = "";
        for (let index = 0; index < count; index++) { const next = value + String.fromCharCode(97 + (index % 26)).repeat(size); history.record(state(value), state(next), "format"); value = next; }
        return value;
    };
    const countUndo = (history, value) => {
        let steps = 0;
        for (let result = history.undo(value); result; result = history.undo(value)) { value = result.value; steps++; }
        return steps;
    };
    const limited = createHistory({ now: () => 0, limit: 3 });
    assert.equal(countUndo(limited, chain(limited, 10, 1)), 3);
    const heavy = createHistory({ now: () => 0, limit: 100, maxBytes: 300 });
    const steps = countUndo(heavy, chain(heavy, 20, 40));
    assert.ok(steps >= 1 && steps <= 3, `guardou ${steps}`);
});

test("se o texto já não corresponde ao que o passo espera, limpa-se em vez de corromper", () => {
    const { history } = clocked();
    history.record(state("ab"), state("abc"), "format");
    assert.equal(history.undo("TOTALMENTE OUTRO"), null);
    assert.equal(history.canUndo(), false);
    assert.equal(history.canRedo(), false);
});

test("clear apaga tudo e operações sem alteração não criam passos", () => {
    const { history } = clocked();
    history.record(state("a"), state("a"), "format");
    assert.equal(history.canUndo(), false);
    history.record(state("a"), state("b"), "format");
    history.clear();
    assert.equal(history.canUndo(), false);
    assert.equal(history.canRedo(), false);
});
