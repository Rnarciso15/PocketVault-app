// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createVaultDialogs } from "../../src/PocketVault.Web/Client/ui/vault-dialogs.js";

// Entrada e saída do <dialog>: o movimento é um detalhe visual; o resultado, o bloqueio e o texto não dependem dele.
function fixture() {
    const nodes = [];
    const events = [];
    const pending = [];
    const doc = { activeElement: { isConnected: true, focus() { doc.restored = true; } } };
    doc.createElement = tag => {
        const node = new EventTarget();
        Object.assign(node, { tag, children: [], value: "", textContent: "",
            setAttribute(name, value) { this[name] = value; },
            append(...items) { this.children.push(...items); },
            replaceChildren() { this.children = []; },
            showModal() { this.open = true; events.push("open"); }, close() { this.open = false; events.push("close"); },
            remove() { this.removed = true; }, focus() { doc.activeElement = this; }, select() { this.selected = true; } });
        nodes.push(node); return node;
    };
    doc.body = doc.createElement("body");
    const motion = {
        dialog: element => events.push(`dialog:${element.tag}`),
        leave: (element, done) => { events.push(`leave:${element.tag}`); pending.push(done); }
    };
    return { doc, nodes, events, pending, dialogs: createVaultDialogs(doc, motion), find: tag => nodes.find(n => n.tag === tag) };
}
const submit = f => f.find("form").dispatchEvent(new Event("submit", { cancelable: true }));

test("o diálogo entra com o movimento depois de aberto", () => {
    const f = fixture(); f.dialogs.confirm("Apagar entrada sintética?");
    assert.deepEqual(f.events, ["open", "dialog:dialog"]);
});

test("a decisão do utilizador resolve já; o fecho e a limpeza esperam pela saída", async () => {
    const f = fixture(); const result = f.dialogs.confirm("Apagar entrada sintética?");
    submit(f);
    assert.equal(await result, true, "a resposta não espera pela animação");
    assert.deepEqual(f.events.slice(2), ["leave:dialog"]);
    assert.equal(f.find("dialog").open, true, "o diálogo continua visível durante a saída");
    assert.equal(f.find("dialog").removed, undefined);
    f.pending.shift()();
    assert.equal(f.find("dialog").open, false);
    assert.equal(f.find("dialog").removed, true);
    assert.equal(f.find("p").textContent, "");
    assert.equal(f.doc.restored, true, "o foco volta ao sítio de origem no fim");
});

test("o bloqueio limpa um diálogo já em saída sem esperar pela animação", async () => {
    const f = fixture(); const result = f.dialogs.confirm("Apagar a entrada sintética Banco?");
    f.find("button").dispatchEvent(new Event("click"));
    assert.equal(await result, false);
    f.doc.restored = false;
    f.dialogs.cancel();
    const dialog = f.find("dialog");
    assert.equal(dialog.removed, true, "o bloqueio remove já o diálogo");
    assert.equal(dialog.open, false);
    assert.equal(f.find("p").textContent, "", "o texto que podia vir do cofre desaparece");
    f.pending.shift()();
    assert.equal(f.doc.restored, false, "o fim tardio da animação não repete a limpeza nem muda o foco");
});

test("o bloqueio sobre um diálogo aberto continua imediato e sem saída animada", async () => {
    const f = fixture(); const result = f.dialogs.confirm("Texto sintético");
    f.dialogs.cancel();
    assert.equal(await result, false);
    assert.ok(!f.events.includes("leave:dialog"));
    assert.equal(f.find("dialog").removed, true);
});

test("abrir outro diálogo fecha o anterior de imediato", async () => {
    const f = fixture(); const first = f.dialogs.confirm("Primeiro"); f.dialogs.prompt("Segundo", "Pasta");
    assert.equal(await first, false);
    assert.ok(!f.events.includes("leave:dialog"));
    assert.equal(f.nodes.filter(n => n.tag === "dialog")[0].removed, true);
});

test("sem movimento o comportamento é o síncrono de sempre", async () => {
    const nodes = [];
    const doc = { activeElement: { isConnected: true, focus() { doc.restored = true; } },
        createElement: tag => { const node = new EventTarget(); Object.assign(node, { tag, children: [], setAttribute() {}, append() {}, replaceChildren() {}, showModal() {}, close() {}, remove() { this.removed = true; }, focus() {} }); nodes.push(node); return node; } };
    doc.body = doc.createElement("body");
    const result = createVaultDialogs(doc).confirm("Texto sintético");
    nodes.find(n => n.tag === "form").dispatchEvent(new Event("submit", { cancelable: true }));
    assert.equal(await result, true);
    assert.equal(nodes.find(n => n.tag === "dialog").removed, true);
});
