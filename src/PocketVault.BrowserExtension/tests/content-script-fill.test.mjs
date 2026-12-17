// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import vm from "node:vm";
import { test } from "node:test";

const source = await readFile(new URL("../src/autofill/content-script.js", import.meta.url), "utf8");
const id = "abcdefghijklmnopabcdefghijklmnop";

function makeField(type, name) {
    const events = [];
    const field = { type, name, autocomplete: "", disabled: false, readOnly: false, value: "", parentElement: null,
        getClientRects: () => [{}], getBoundingClientRect: () => ({ left: 10, top: 10, width: 120, height: 24, right: 130, bottom: 34 }),
        dispatchEvent: event => events.push(event.type), get events() { return events; } };
    return field;
}

function runContent({ pageUrl = "https://example.test/login", forms = [], inputs = null, shadowHosts = [], response = { ok: true, operationId: "00000000-0000-4000-8000-000000000001", pageUrl, username: "ana", password: "synthetic-secret" } } = {}) {
    let listener;
    const observers = [];
    const sent = [];
    const runtime = {
        id,
        getURL: path => `chrome-extension://${id}/${path}`,
        onMessage: { addListener(callback) { listener = callback; } },
        async sendMessage(message) { assert.equal(message.type, "CONTENT_FILL_READY"); assert.equal(message.operationId, "00000000-0000-4000-8000-000000000001"); sent.push(message); return typeof response === "function" ? response(message) : response; }
    };
    const window = {};
    window.top = window;
    const document = { forms, documentElement: {} };
    if (inputs) document.querySelectorAll = selector => selector === "input" ? inputs : selector === "*" ? shadowHosts : [];
    const globalThis = { chrome: { runtime }, innerWidth: 1280, innerHeight: 720 };
    const context = vm.createContext({ globalThis, chrome: { runtime }, location: { protocol: new URL(pageUrl).protocol, href: pageUrl }, window, document,
        URL, Event: class { constructor(type) { this.type = type; } }, setTimeout, clearTimeout, Promise, Array, String, RegExp,
        getComputedStyle: () => ({ display: "block", visibility: "visible", opacity: "1" }),
        MutationObserver: class { constructor(callback) { this.callback = callback; observers.push(this); } observe() {} disconnect() {} }
    });
    vm.runInContext(source, context);
    return { runtime, sent, get listener() { return listener; }, triggerMutations() { for (const observer of observers) observer.callback(); } };
}

test("content script requires the worker, confirms its live URL, and fills without submitting", async () => {
    const username = makeField("email", "username");
    const password = makeField("password", "password");
    const form = { fields: { username, password }, querySelectorAll: () => [username, password], getClientRects: () => [{}], getBoundingClientRect: () => ({ left: 0, top: 0, width: 1280, height: 720, right: 1280, bottom: 720 }), requestSubmit() { this.submitted = true; } };
    username.form = form;
    password.form = form;
    username.parentElement = form;
    password.parentElement = form;
    const page = runContent({ forms: [form] });
    const result = await new Promise(resolve => {
        const accepted = page.listener({ type: "PREPARE_FILL", operationId: "00000000-0000-4000-8000-000000000001", tabId: 7, pageUrl: "https://example.test/login", documentId: "doc-1" },
            { id, url: `chrome-extension://${id}/worker/index.js` }, resolve);
        assert.equal(accepted, true);
    });
    assert.equal(JSON.stringify(result), JSON.stringify({ ok: true, reason: "FILLED", step: "FULL" }));
    assert.equal(username.value, "ana");
    assert.equal(password.value, "synthetic-secret");
    assert.deepEqual(username.events, ["input", "change"]);
    assert.deepEqual(password.events, ["input", "change"]);
    assert.equal(form.submitted, undefined);
});

test("content script ignores page-forged commands and refuses stale pages", async () => {
    const username = makeField("text", "username");
    const password = makeField("password", "password");
    const form = { querySelectorAll: () => [username, password], getClientRects: () => [{}], getBoundingClientRect: () => ({ left: 0, top: 0, width: 1280, height: 720, right: 1280, bottom: 720 }) };
    username.form = form;
    password.form = form;
    username.parentElement = form;
    password.parentElement = form;
    const page = runContent({ forms: [form] });
    assert.equal(page.listener({ type: "PREPARE_FILL" }, { id: "evil", url: "https://evil.test" }, () => {}), false);
    const result = await new Promise(resolve => page.listener({ type: "PREPARE_FILL", operationId: "00000000-0000-4000-8000-000000000001", tabId: 7,
        pageUrl: "https://example.test/other", documentId: "doc-1" }, { id, url: `chrome-extension://${id}/worker/index.js` }, resolve));
    assert.equal(JSON.stringify(result), JSON.stringify({ ok: false, reason: "INVALID_CONTEXT" }));
    assert.equal(password.value, "");
});

test("dynamic forms are found before asking the worker to disclose the selected credential", async () => {
    const formHolder = [];
    const page = runContent({ forms: formHolder });
    let result;
    const finished = new Promise(resolve => {
        page.listener({ type: "PREPARE_FILL", operationId: "00000000-0000-4000-8000-000000000001", tabId: 7, pageUrl: "https://example.test/login", documentId: null },
            { id, url: `chrome-extension://${id}/worker/index.js` }, value => { result = value; resolve(value); });
    });
    const username = makeField("text", "username");
    const password = makeField("password", "password");
    const form = { querySelectorAll: () => [username, password], getClientRects: () => [{}], getBoundingClientRect: () => ({ left: 0, top: 0, width: 1280, height: 720, right: 1280, bottom: 720 }) };
    username.form = form;
    password.form = form;
    username.parentElement = form;
    password.parentElement = form;
    formHolder.push(form);
    page.triggerMutations();
    await finished;
    assert.equal(JSON.stringify(result), JSON.stringify({ ok: true, reason: "FILLED", step: "FULL" }));
    assert.equal(username.value, "ana");
    assert.equal(password.value, "synthetic-secret");
});


// ---- Deteção alargada: duas etapas, campos sem <form>, shadow DOM aberto (ADR-0109) ----
const OP = "00000000-0000-4000-8000-000000000001";
const worker = { id, url: `chrome-extension://${id}/worker/index.js` };
function prepare(page) {
    return new Promise(resolve => page.listener({ type: "PREPARE_FILL", operationId: OP, tabId: 7, pageUrl: "https://example.test/login", documentId: null }, worker, resolve));
}
function field(type, attrs = {}) {
    const item = makeField(type, attrs.name ?? "");
    Object.assign(item, { autocomplete: attrs.autocomplete ?? "", id: attrs.id ?? "", form: attrs.form ?? null });
    item.getAttribute = name => (name === "placeholder" ? attrs.placeholder ?? null : name === "aria-label" ? attrs.ariaLabel ?? null : null);
    return item;
}

test("first step of a two-step login fills only the username and never asks the worker for the password", async () => {
    const email = field("email", { name: "email", autocomplete: "username" });
    const page = runContent({ inputs: [email], response: { ok: true, operationId: OP, pageUrl: "https://example.test/login", username: "ana", password: "" } });
    const result = await prepare(page);
    assert.equal(JSON.stringify(result), JSON.stringify({ ok: true, reason: "FILLED", step: "USERNAME" }));
    assert.equal(email.value, "ana");
    assert.equal(page.sent[0].step, "USERNAME");
});

test("second step of a two-step login fills only the current-password field", async () => {
    const password = field("password", { name: "pw", autocomplete: "current-password" });
    const page = runContent({ inputs: [password], response: { ok: true, operationId: OP, pageUrl: "https://example.test/login", username: "", password: "synthetic-secret" } });
    const result = await prepare(page);
    assert.equal(JSON.stringify(result), JSON.stringify({ ok: true, reason: "FILLED", step: "PASSWORD" }));
    assert.equal(password.value, "synthetic-secret");
    assert.equal(page.sent[0].step, "PASSWORD");
});

test("a lone new-password field is never filled with a stored credential", async () => {
    const password = field("password", { name: "pw", autocomplete: "new-password" });
    const page = runContent({ inputs: [password] });
    assert.equal((await prepare(page)).reason, "NO_LOGIN_FORM");
    assert.equal(password.value, "");
});

test("an email field next to search or one-time-code fields is not taken for a login step", async () => {
    const search = field("text", { name: "q", placeholder: "Pesquisar" });
    const otp = field("text", { name: "otp", autocomplete: "one-time-code" });
    const page = runContent({ inputs: [search, otp] });
    assert.equal((await prepare(page)).reason, "NO_LOGIN_FORM");
});

test("two competing username fields without a password are ambiguous and nothing is requested", async () => {
    const first = field("email", { name: "email" });
    const second = field("email", { name: "email2" });
    const page = runContent({ inputs: [first, second] });
    assert.equal((await prepare(page)).reason, "NO_LOGIN_FORM");
    assert.equal(page.sent.length, 0);
});

test("a login without a form element is filled completely, and a complete form wins over a newsletter email field", async () => {
    const username = field("text", { name: "user", autocomplete: "username" });
    const password = field("password", { name: "pw", autocomplete: "current-password" });
    const newsletter = field("email", { name: "newsletter_email" });
    const page = runContent({ inputs: [username, password, newsletter] });
    const result = await prepare(page);
    assert.equal(result.ok, true);
    assert.equal(result.step, "FULL");
    assert.equal(username.value, "ana");
    assert.equal(password.value, "synthetic-secret");
    assert.equal(newsletter.value, "");
});

test("fields inside an open shadow root are found, and the host's own visibility is respected", async () => {
    const username = field("email", { name: "email", autocomplete: "username" });
    const password = field("password", { name: "pw", autocomplete: "current-password" });
    const shadowRoot = { querySelectorAll: selector => (selector === "input" ? [username, password] : []) };
    const host = { shadowRoot };
    for (const item of [username, password]) { item.getRootNode = () => shadowRoot; shadowRoot.host = host; }
    const page = runContent({ inputs: [], shadowHosts: [host] });
    const result = await prepare(page);
    assert.equal(result.ok, true);
    assert.equal(password.value, "synthetic-secret");
});

test("the fill dispatches framework-compatible events and does not blur or submit", async () => {
    const username = field("email", { name: "email", autocomplete: "username" });
    const password = field("password", { name: "pw", autocomplete: "current-password" });
    const page = runContent({ inputs: [username, password] });
    await prepare(page);
    assert.deepEqual(password.events, ["input", "change"]);
});

test("a field that changes between detection and fill aborts without writing", async () => {
    const email = field("email", { name: "email", autocomplete: "username" });
    const page = runContent({ inputs: [email], response: message => { email.getClientRects = () => []; return { ok: true, operationId: OP, pageUrl: "https://example.test/login", username: "ana", password: "" }; } });
    const result = await prepare(page);
    assert.equal(result.ok, false);
    assert.equal(email.value, "");
});
