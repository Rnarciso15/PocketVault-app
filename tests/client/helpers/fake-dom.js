// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// DOM mínimo para testar o editor ao vivo em Node (sem jsdom): nós, texto, atributos, eventos e seleção.
// Só o que o editor usa. Nada aqui executa HTML: não existe innerHTML.

export class FakeNode {
    constructor(doc, nodeType) { this.ownerDocument = doc; this.nodeType = nodeType; this.parentNode = null; this.childNodes = []; }
    get firstChild() { return this.childNodes[0] ?? null; }
    get lastChild() { return this.childNodes[this.childNodes.length - 1] ?? null; }
    get nextSibling() { const list = this.parentNode?.childNodes; return list ? list[list.indexOf(this) + 1] ?? null : null; }
    contains(node) { for (let at = node; at; at = at.parentNode) if (at === this) return true; return false; }
    #detach(node) { if (node.parentNode) node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1); node.parentNode = null; }
    #adopt(nodes) {
        const flat = nodes.flatMap(node => (node.nodeName === "#fragment" ? [...node.childNodes] : [node]));
        for (const node of flat) { this.#detach(node); node.parentNode = this; }
        return flat;
    }
    append(...nodes) { this.childNodes.push(...this.#adopt(nodes.map(node => (typeof node === "string" ? this.ownerDocument.createTextNode(node) : node)))); }
    appendChild(node) { this.append(node); return node; }
    insertBefore(node, reference) {
        const flat = this.#adopt([node]);
        const at = reference ? this.childNodes.indexOf(reference) : this.childNodes.length;
        this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, ...flat);
        return node;
    }
    removeChild(node) { this.#detach(node); return node; }
    remove() { this.#detach(this); }
    replaceWith(node) { const parent = this.parentNode; parent.insertBefore(node, this); this.#detach(this); }
    replaceChildren(...nodes) { for (const child of [...this.childNodes]) this.#detach(child); this.append(...nodes); }
}

export class FakeText extends FakeNode {
    constructor(doc, data) { super(doc, 3); this.data = String(data); this.nodeName = "#text"; }
    get length() { return this.data.length; }
    get textContent() { return this.data; }
    set textContent(value) { this.data = String(value); }
}

export class FakeElement extends FakeNode {
    constructor(doc, tagName) {
        super(doc, 1);
        this.tagName = tagName.toUpperCase(); this.nodeName = this.tagName;
        this.attributes = new Map(); this.listeners = new Map(); this.className = ""; this.hidden = false; this.value = ""; this.dataset = {};
    }
    get textContent() { return this.childNodes.map(child => child.textContent).join(""); }
    set textContent(value) { this.replaceChildren(String(value)); }
    setAttribute(name, value) { this.attributes.set(name, String(value)); }
    getAttribute(name) { return this.attributes.has(name) ? this.attributes.get(name) : null; }
    hasAttribute(name) { return this.attributes.has(name); }
    removeAttribute(name) { this.attributes.delete(name); }
    addEventListener(type, handler) { this.listeners.set(type, [...(this.listeners.get(type) ?? []), handler]); }
    removeEventListener(type, handler) { this.listeners.set(type, (this.listeners.get(type) ?? []).filter(item => item !== handler)); }
    dispatch(type, init = {}) {
        const event = { type, target: this, defaultPrevented: false, cancelable: true, preventDefault() { this.defaultPrevented = true; }, stopPropagation() { this.stopped = true; }, ...init };
        for (const handler of this.listeners.get(type) ?? []) handler(event);
        return event;
    }
    closest(selector) {
        const test = node => (selector.startsWith(".") ? node.className?.split(" ").includes(selector.slice(1)) : selector.startsWith("[") ? node.hasAttribute?.(selector.slice(1, selector.indexOf("]")).split("=")[0]) : false);
        for (let at = this; at && at.nodeType === 1; at = at.parentNode) if (test(at)) return at;
        return null;
    }
    focus() { this.ownerDocument.activeElement = this; }
    setSelectionRange(start, end) { this.selectionStart = start; this.selectionEnd = end; }
    all() { return this.childNodes.flatMap(child => (child.nodeType === 1 ? [child, ...child.all()] : [child])); }
    /// Seletores simples e separados por vírgulas: [atributo], [atributo="valor"], .classe, etiqueta.
    querySelectorAll(selector) {
        const tests = selector.split(",").map(part => part.trim()).map(part => {
            const attribute = /^\[([\w-]+)(?:="([^"]*)")?\]$/.exec(part);
            if (attribute) return node => node.hasAttribute(attribute[1]) && (attribute[2] === undefined || node.getAttribute(attribute[1]) === attribute[2]);
            if (part.startsWith(".")) return node => node.className.split(" ").includes(part.slice(1));
            return node => node.tagName === part.toUpperCase();
        });
        return this.all().filter(node => node.nodeType === 1 && tests.some(test => test(node)));
    }
    querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
}

export class FakeSelection {
    constructor() { this.anchorNode = null; this.anchorOffset = 0; this.focusNode = null; this.focusOffset = 0; }
    get rangeCount() { return this.anchorNode ? 1 : 0; }
    setBaseAndExtent(anchorNode, anchorOffset, focusNode, focusOffset) { Object.assign(this, { anchorNode, anchorOffset, focusNode, focusOffset }); }
    collapse(node, offset) { this.setBaseAndExtent(node, offset, node, offset); }
    removeAllRanges() { this.anchorNode = this.focusNode = null; }
}

export class FakeDocument {
    constructor() {
        this.created = 0; this.activeElement = null; this.listeners = new Map(); this.selection = new FakeSelection();
        this.defaultView = { getSelection: () => this.selection, InputEvent: { prototype: { getTargetRanges() {} } }, open: (...args) => { this.opened.push(args); return null; } };
        this.opened = [];
    }
    createElement(tag) { this.created++; return new FakeElement(this, tag); }
    createTextNode(data) { return new FakeText(this, data); }
    createDocumentFragment() { const node = new FakeElement(this, "#fragment"); node.nodeName = "#fragment"; return node; }
    addEventListener(type, handler) { this.listeners.set(type, [...(this.listeners.get(type) ?? []), handler]); }
    removeEventListener(type, handler) { this.listeners.set(type, (this.listeners.get(type) ?? []).filter(item => item !== handler)); }
    dispatch(type, init = {}) { for (const handler of this.listeners.get(type) ?? []) handler({ type, ...init }); }
}

/// Todos os nós de texto de um nó, por ordem.
export function textNodes(node) { return node.nodeType === 3 ? [node] : node.childNodes.flatMap(textNodes); }
