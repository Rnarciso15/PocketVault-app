// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { bindPasswordVisibility, LOCK_EVENT } from "../../src/PocketVault.Web/Client/ui/password-visibility.js";

class Element extends EventTarget {
    attributes = new Map();
    setAttribute(name, value) { this.attributes.set(name, value); }
    getAttribute(name) { return this.attributes.get(name); }
}

function fixture() {
    const doc = new Element();
    const root = new Element();
    const fields = ["one", "two"].map(id => {
        const input = { id, type: "password", value: "Synthetic-Only!", disabled: false };
        const button = new Element();
        button.setAttribute("data-password-toggle", id);
        button.setAttribute("data-password-label", "a password");
        const show = {}, hide = {};
        button.querySelector = s => s.includes("show") ? show : hide;
        const wrapper = new Element();
        wrapper.contains = e => e === input || e === button;
        button.closest = () => wrapper;
        return { input, button, wrapper, show, hide };
    });
    root.ownerDocument = doc;
    root.querySelectorAll = () => fields.map(f => f.button);
    root.querySelector = s => fields.find(f => s === `#${f.input.id}`).input;
    const dispose = bindPasswordVisibility(root);
    return { root, doc, fields, dispose };
}

test("mostrar/ocultar altera apenas o campo escolhido e atualiza nome, estado e ícone", () => {
    const { fields: [a, b] } = fixture();
    a.button.dispatchEvent(new Event("click"));
    assert.equal(a.input.type, "text");
    assert.equal(b.input.type, "password");
    assert.equal(a.input.value, "Synthetic-Only!");
    assert.equal(a.button.getAttribute("aria-pressed"), "true");
    // O nome é constante; o estado vai só em aria-pressed (senão o leitor de ecrã diria «Esconder a password, premido»).
    assert.equal(a.button.getAttribute("aria-label"), "Mostrar a password");
    assert.equal(a.show.hidden, true);
    assert.equal(a.hide.hidden, false);
    a.button.dispatchEvent(new Event("click"));
    assert.equal(a.input.type, "password");
    assert.equal(a.button.title, "Mostrar a password");
});

test("repõe a máscara ao sair do grupo, submeter e ocultar a página", () => {
    const { root, doc, fields: [a] } = fixture();
    const focus = target => {
        const e = new Event("focusout");
        Object.defineProperty(e, "relatedTarget", { value: target });
        a.wrapper.dispatchEvent(e);
    };
    a.button.dispatchEvent(new Event("click"));
    focus(a.input);
    assert.equal(a.input.type, "text");
    focus(null);
    assert.equal(a.input.type, "password");
    a.button.dispatchEvent(new Event("click"));
    root.dispatchEvent(new Event("submit"));
    assert.equal(a.input.type, "password");
    a.button.dispatchEvent(new Event("click"));
    doc.visibilityState = "hidden";
    doc.dispatchEvent(new Event("visibilitychange"));
    assert.equal(a.input.type, "password");
});

test("campos desativados não são revelados e dispose remove os listeners", () => {
    const { dispose, fields: [a] } = fixture();
    a.input.disabled = true;
    a.button.dispatchEvent(new Event("click"));
    assert.equal(a.input.type, "password");
    a.input.disabled = false;
    a.button.dispatchEvent(new Event("click"));
    dispose();
    assert.equal(a.input.type, "password");
    a.button.dispatchEvent(new Event("click"));
    assert.equal(a.input.type, "password");
});

test("bloquear o cofre volta a ocultar qualquer password revelada", () => {
    const { root, fields: [a, b] } = fixture();
    a.button.dispatchEvent(new Event("click"));
    b.button.dispatchEvent(new Event("click"));
    assert.equal(a.input.type, "text");
    assert.equal(b.input.type, "text");
    root.dispatchEvent(new Event(LOCK_EVENT));
    assert.equal(a.input.type, "password");
    assert.equal(b.input.type, "password");
});
