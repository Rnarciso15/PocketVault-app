// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createI18n } from "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import vm from "node:vm";

const detectionSource = await readFile(new URL("../src/save-prompt/form-detection.js", import.meta.url), "utf8");
const contentSource = await readFile(new URL("../src/save-prompt/content.js", import.meta.url), "utf8");
const SECRET = "Synthetic-Secret-1";

function element(tagName, props = {}) {
    const node = {
        tagName, isConnected: true, disabled: false, readOnly: false, parentElement: null, attributes: {},
        style: { values: {}, setProperty(name, value, priority) { let normalized = value === "0" && ["top", "left", "right", "margin", "padding", "border"].includes(name) ? "0px" : value;
            // Chrome 159 devolve `none` para `background: transparent`; a verificação de integridade não pode depender do literal.
            if (name === "background" && value === "transparent") normalized = "none"; this.values[name] = `${normalized}${priority ? " !important" : ""}`; }, getPropertyValue(name) { return (this.values[name] ?? "").replace(" !important", ""); }, getPropertyPriority(name) { return (this.values[name] ?? "").endsWith(" !important") ? "important" : ""; } },
        getAttribute(name) { return this.attributes[name] ?? null; },
        setAttribute(name, value) { this.attributes[name] = String(value); },
        getClientRects() { return node.isConnected ? [{}] : []; },
        getBoundingClientRect() { return { left: 0, top: 0, width: 200, height: 30, right: 200, bottom: 30 }; },
        closest() { return null; },
        remove() { node.isConnected = false; },
        listeners: {},
        addEventListener(type, fn) { node.listeners[type] = fn; },
        ...props
    };
    return node;
}
function input(type, props = {}) { return element("INPUT", { type, name: "", id: "", autocomplete: "", value: "", ...props }); }

function harness({ protocol = "https:", hostname = "login.example.com", top = true, userActivation = { isActive: true }, queryResponse = { show: false }, settledResponse = { show: true, nonce: "0123456789abcdef0123456789abcdef" }, captureResponse = { ok: true, state: "CAPTURED" } } = {}) {
    const listeners = {};
    const windowListeners = {};
    const sent = [];
    const observers = [];
    const appended = [];
    const user = input("email", { name: "email", autocomplete: "username", value: "ana@example.test" });
    const password = input("password", { name: "password", value: SECRET });
    const submit = element("BUTTON", { type: "submit" });
    const form = element("FORM", { fields: [user, password, submit], querySelectorAll() { return [user, password]; } });
    for (const item of [user, password, submit]) { item.form = form; item.parentElement = form; }
    submit.closest = selector => (selector.includes("button") ? submit : null);
    const document = {
        forms: [form],
        documentElement: element("HTML", { append(child) { appended.push(child); child.isConnected = true; } }),
        addEventListener(type, fn, capture) { (listeners[type] ??= []).push({ fn, capture }); },
        createElement(tag) { return element(tag.toUpperCase(), { contentWindow: { tag: "bar-window" } }); },
        querySelectorAll() { return [user, password]; }
    };
    const window = { addEventListener(type, fn) { (windowListeners[type] ??= []).push(fn); } };
    window.top = top ? window : {};
    const runtime = {
        id: "ext-id",
        getURL: path => `chrome-extension://ext-id/${path}`,
        async sendMessage(message) {
            sent.push(structuredClone(message));
            if (message.type === "SAVE_PROMPT_QUERY") return queryResponse;
            if (message.type === "SAVE_PROMPT_SETTLED") return settledResponse;
            if (message.type === "SAVE_CANDIDATE") return captureResponse;
            return { ok: true, state: "CAPTURED" };
        }
    };
    const timers = [];
    const computed = {};
    class MutationObserver { constructor(fn) { this.fn = fn; observers.push(this); } observe(target, options) { this.target = target; this.options = options; } disconnect() { this.disconnected = true; } }
    const context = {
        chrome: { runtime, i18n: createI18n() }, document, window, location: { protocol, hostname, href: `${protocol}//${hostname}/signin` },
        navigator: userActivation === undefined ? {} : { userActivation },
        getComputedStyle() { return { display: "block", visibility: "visible", opacity: "1", getPropertyValue: name => computed[name] ?? "" }; },
        setTimeout(fn, ms) { timers.push({ fn, ms }); return timers.length; }, clearTimeout() {}, MutationObserver, URL, structuredClone
    };
    context.globalThis = context;
    vm.runInNewContext(detectionSource, context, { filename: "form-detection.js" });
    vm.runInNewContext(contentSource, context, { filename: "content.js" });
    const dispatch = (type, event) => { for (const { fn } of listeners[type] ?? []) fn(event); };
    return {
        sent, form, user, password, submit, appended, observers, timers, windowListeners, listeners, computed,
        type(isTrusted = true) { dispatch("input", { type: "input", isTrusted, target: password }); },
        submitForm(isTrusted = true) { dispatch("submit", { type: "submit", isTrusted, target: form }); },
        click(isTrusted = true) { dispatch("click", { type: "click", isTrusted, target: submit }); },
        enter(isTrusted = true) { dispatch("keydown", { type: "keydown", key: "Enter", isTrusted, target: password }); },
        escape(isTrusted = true) { dispatch("keydown", { type: "keydown", key: "Escape", isTrusted, target: password }); },
        async flush() { for (let i = 0; i < 10; i++) await Promise.resolve(); },
        async runTimers() { const pending = timers.splice(0); for (const timer of pending) timer.fn(); await this.flush(); }
    };
}
const candidates = h => h.sent.filter(message => message.type === "SAVE_CANDIDATE");

test("trusted typing then trusted submit sends one minimal candidate", async () => {
    const h = harness();
    h.type();
    h.submitForm();
    await h.flush();
    assert.equal(candidates(h).length, 1);
    assert.deepEqual(Object.keys(candidates(h)[0]).sort(), ["kind", "password", "type", "username"]);
    assert.equal(candidates(h)[0].username, "ana@example.test");
});

test("nothing is sent while typing, only after submission", async () => {
    const h = harness();
    h.type(); h.type();
    await h.flush();
    assert.equal(candidates(h).length, 0);
});

test("MUTATION GUARD: untrusted submit, click or Enter never capture", async () => {
    const h = harness();
    h.type();
    h.submitForm(false); h.click(false); h.enter(false);
    await h.flush();
    assert.equal(candidates(h).length, 0);
});

test("MUTATION GUARD: script-filled password (no trusted input) never captures", async () => {
    const h = harness();
    h.type(false);
    h.submitForm();
    await h.flush();
    assert.equal(candidates(h).length, 0);
});

test("submission without transient user activation is ignored", async () => {
    const h = harness({ userActivation: { isActive: false } });
    h.type();
    h.submitForm();
    await h.flush();
    assert.equal(candidates(h).length, 0);
});

test("click on submit button (SPA) captures once even if submit follows", async () => {
    const h = harness();
    h.type();
    h.click();
    h.submitForm();
    await h.flush();
    assert.equal(candidates(h).length, 1);
});

test("Enter in the password field captures (SPA without submit)", async () => {
    const h = harness();
    h.type();
    h.enter();
    await h.flush();
    assert.equal(candidates(h).length, 1);
});

test("inert on http pages, file pages and embedded frames; active on localhost", async () => {
    for (const options of [{ protocol: "http:", hostname: "example.com" }, { protocol: "file:", hostname: "" }, { top: false }]) {
        const h = harness(options);
        h.type(); h.submitForm();
        await h.flush();
        assert.equal(h.sent.length, 0, JSON.stringify(options));
    }
    const local = harness({ protocol: "http:", hostname: "localhost" });
    local.type(); local.submitForm();
    await local.flush();
    assert.equal(candidates(local).length, 1);
});

test("SPA: password field gone after submission asks the worker and shows the bar", async () => {
    const h = harness();
    h.type(); h.submitForm();
    await h.flush();
    h.password.isConnected = false;
    await h.runTimers();
    assert.ok(h.sent.some(message => message.type === "SAVE_PROMPT_SETTLED"));
    assert.equal(h.appended.length, 1);
    assert.equal(h.appended[0].src, "chrome-extension://ext-id/save-prompt/bar.html");
});

test("SPA: password still visible (failed login) discards without a prompt", async () => {
    const h = harness();
    h.type(); h.submitForm();
    await h.flush();
    await h.runTimers();
    assert.ok(h.sent.some(message => message.type === "SAVE_CANDIDATE_DISCARD"));
    assert.equal(h.appended.length, 0);
});

test("SPA: if the worker acknowledges after submit removed the password field, settles immediately", async () => {
    let acknowledge;
    const captureResponse = new Promise(resolve => { acknowledge = resolve; });
    const h = harness({ captureResponse });
    h.type(); h.submitForm();
    h.password.isConnected = false;
    acknowledge({ ok: true, state: "CAPTURED" });
    await h.flush();
    assert.ok(h.sent.some(message => message.type === "SAVE_PROMPT_SETTLED"));
    assert.equal(h.timers.some(timer => timer.ms === 4000), false, "não aguarda o fallback depois de já ter desaparecido");
    assert.equal(h.appended.length, 1);
});

test("new document asks for a pending prompt and builds a hardened iframe", async () => {
    const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
    await h.flush();
    assert.equal(h.sent[0].type, "SAVE_PROMPT_QUERY");
    const frame = h.appended[0];
    assert.ok(frame, "iframe criado");
    assert.equal(frame.tagName, "IFRAME");
    assert.equal(frame.style.values.position, "fixed !important");
    assert.equal(frame.style.values["z-index"], "2147483647 !important");
    assert.equal(frame.style.values.opacity, "1 !important");
    assert.equal(frame.style.values.top, "8px !important", "cartão no canto superior direito");
    assert.equal(frame.style.values.right, "8px !important");
    assert.equal(frame.style.values.left, "auto !important");
    assert.equal(frame.style.values.width, "392px !important");
    assert.equal(frame.getAttribute("title"), "PocketVault: guardar password");
    assert.equal(JSON.stringify(h.sent).includes(SECRET), false);
});

test("MUTATION GUARD (clickjacking de DOM): esconder o <html> por regras da página fecha a barra como adulterada", async () => {
    for (const [name, value] of [["opacity", "0.01"], ["mask-image", "linear-gradient(transparent, transparent)"], ["clip-path", "inset(0 0 100% 0)"],
        ["mix-blend-mode", "multiply"], ["visibility", "hidden"], ["filter", "opacity(0.01)"], ["isolation", "isolate"]]) {
        const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
        await h.flush();
        const frame = h.appended[0];
        assert.equal(frame.isConnected, true, name);
        h.computed[name] = value;
        h.observers.at(-1).fn([{ type: "attributes", target: h.appended[0].ownerDocument ?? frame }]);
        await h.flush();
        assert.ok(h.sent.some(message => message.type === "SAVE_PROMPT_TAMPERED"), `${name}: devia reportar adulteração`);
        assert.equal(frame.isConnected, false, name);
    }
});

test("MUTATION GUARD: tampering with the iframe is reported and the bar closes", async () => {
    const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
    await h.flush();
    const frame = h.appended[0];
    frame.style.values.opacity = "0";
    h.observers.at(-1).fn([{ type: "attributes", target: frame }]);
    await h.flush();
    assert.ok(h.sent.some(message => message.type === "SAVE_PROMPT_TAMPERED"));
    assert.equal(frame.isConnected, false);
});

test("NONCE: o nonce segue só para o iframe criado pelo content script, ao carregar, com a origem da extensão como destino", async () => {
    const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
    await h.flush();
    const frame = h.appended[0];
    const posted = [];
    frame.contentWindow = { postMessage: (data, target) => posted.push({ data, target }) };
    frame.listeners.load();
    assert.equal(JSON.stringify(posted), JSON.stringify([{ data: { type: "pocketvault-save-prompt-nonce", nonce: "0123456789abcdef0123456789abcdef" }, target: "chrome-extension://ext-id" }]));
});

test("NONCE: sem nonce na resposta do worker a barra não é criada", async () => {
    const h = harness({ queryResponse: { show: true } });
    await h.flush();
    assert.equal(h.appended.length, 0);
});

test("MUTATION GUARD: o estilo serializado pelo browser (background transparent -> none) não é tomado por adulteração", async () => {
    const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
    await h.flush();
    const frame = h.appended[0];
    assert.equal(frame.style.getPropertyValue("background"), "none");
    h.observers.at(-1).fn([{ type: "attributes", target: frame }]);
    await h.flush();
    assert.equal(frame.isConnected, true);
    assert.equal(h.sent.some(message => message.type === "SAVE_PROMPT_TAMPERED"), false);
});

test("MUTATION GUARD: perder a prioridade important também é adulteração", async () => {
    const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
    await h.flush();
    const frame = h.appended[0];
    frame.style.values.opacity = "1";
    h.observers.at(-1).fn([{ type: "attributes", target: frame }]);
    await h.flush();
    assert.ok(h.sent.some(message => message.type === "SAVE_PROMPT_TAMPERED"));
});

test("messages from the page window are ignored; only the bar frame may resize or close", async () => {
    const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
    await h.flush();
    const frame = h.appended[0];
    const onMessage = h.windowListeners.message[0];
    onMessage({ source: {}, origin: "chrome-extension://ext-id", data: { type: "pocketvault-save-prompt", action: "close" } });
    onMessage({ source: frame.contentWindow, origin: "https://login.example.com", data: { type: "pocketvault-save-prompt", action: "close" } });
    assert.equal(frame.isConnected, true);
    onMessage({ source: frame.contentWindow, origin: "chrome-extension://ext-id", data: { type: "pocketvault-save-prompt", action: "resize", height: 5000 } });
    assert.notEqual(frame.style.values.height, "5000px !important");
    onMessage({ source: frame.contentWindow, origin: "chrome-extension://ext-id", data: { type: "pocketvault-save-prompt", action: "resize", height: 180 } });
    assert.equal(frame.style.values.height, "180px !important");
    h.observers.at(-1).fn([{ type: "attributes", target: frame }]);
    await h.flush();
    assert.equal(frame.isConnected, true, "uma alteração de altura autorizada continua a respeitar o CSS normalizado pelo browser");
    assert.equal(h.sent.some(message => message.type === "SAVE_PROMPT_TAMPERED"), false);
    onMessage({ source: frame.contentWindow, origin: "chrome-extension://ext-id", data: { type: "pocketvault-save-prompt", action: "close" } });
    assert.equal(frame.isConnected, false);
    assert.equal(h.sent.some(message => message.type === "SAVE_PROMPT_TAMPERED"), false, "fecho próprio não é adulteração");
});

test("trusted Esc on the page dismisses an open bar; untrusted Esc does not", async () => {
    const h = harness({ queryResponse: { show: true, nonce: "0123456789abcdef0123456789abcdef" } });
    await h.flush();
    h.escape(false);
    await h.flush();
    assert.equal(h.appended[0].isConnected, true);
    h.escape(true);
    await h.flush();
    assert.ok(h.sent.some(message => message.type === "SAVE_PROMPT_DISMISS"));
    assert.equal(h.appended[0].isConnected, false);
});

test("MUTATION GUARD (M1): so botoes de envio capturam; type=button e image/submit fora de formulario nao", async () => {
    for (const type of ["button", "menu", "reset"]) {
        const h = harness();
        h.submit.type = type;
        h.type();
        h.click();
        await h.flush();
        assert.equal(candidates(h).length, 0, type);
    }
    for (const type of ["submit", "image", "SUBMIT"]) {
        const h = harness();
        h.submit.type = type;
        h.type();
        h.click();
        await h.flush();
        assert.equal(candidates(h).length, 1, type);
    }
});
