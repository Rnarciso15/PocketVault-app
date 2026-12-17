// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import vm from "node:vm";

const source = await readFile(new URL("../src/autofill/content-script.js", import.meta.url), "utf8");
const operationId = "00000000-0000-4000-8000-000000000001";

function field({ type, name = "", autocomplete = "", visible = true, value = "", rect = { left: 10, top: 10, width: 120, height: 24 }, opacity = "1", clipPath = "none" }) {
    return {
        type, name, autocomplete, value, disabled: false, readOnly: false, isConnected: true,
        form: null, parentElement: null, rect, opacity, clipPath,
        getAttribute(name) { return name === "aria-hidden" ? null : null; },
        getClientRects() { return visible ? [{}] : []; },
        getBoundingClientRect() { return { ...this.rect, right: this.rect.left + this.rect.width, bottom: this.rect.top + this.rect.height }; },
        dispatchEvent() { return true; }
    };
}

function form(...fields) {
    const owner = { fields, parentElement: null, rect: { left: 0, top: 0, width: 1280, height: 720 }, getClientRects() { return [{}]; }, getBoundingClientRect() { return { ...this.rect, right: this.rect.left + this.rect.width, bottom: this.rect.top + this.rect.height }; }, querySelectorAll() { return this.fields; } };
    for (const item of fields) item.parentElement = owner;
    return owner;
}

function harness(forms, { sendMessage = async () => ({ ok: true, operationId, pageUrl: "https://example.com/login", username: "ana", password: "synthetic-secret" }) } = {}) {
    const runtimeListeners = [];
    const runtime = {
        id: "extension-id",
        onMessage: { addListener(listener) { runtimeListeners.push(listener); } },
        getURL(path) { return `chrome-extension://extension-id/${path}`; },
        sendMessage
    };
    const document = { forms, documentElement: {} };
    for (const owner of forms) for (const item of owner.fields) item.form = owner;
    const window = {};
    window.top = window;
    const location = { protocol: "https:", href: "https://example.com/login" };
    class Event { constructor(type, options) { this.type = type; this.bubbles = options?.bubbles; } }
    const context = { globalThis: { chrome: { runtime } }, chrome: { runtime }, document, window, location, Event, URL,
        getComputedStyle(element) { return { display: element.visible === false ? "none" : "block", visibility: "visible", opacity: element.opacity ?? "1", clipPath: element.clipPath ?? "none", maskImage: element.maskImage ?? "none", overflow: element.overflow ?? "visible", overflowX: "visible", overflowY: "visible" }; },
        setTimeout, clearTimeout, MutationObserver: undefined };
    context.globalThis.innerWidth = 1280;
    context.globalThis.innerHeight = 720;
    vm.runInNewContext(source, context, { filename: "content-script.js" });
    return {
        listener: runtimeListeners[0],
        async prepare() {
            return new Promise(resolve => {
                const accepted = this.listener({ type: "PREPARE_FILL", tabId: 7, operationId, pageUrl: location.href, documentId: "doc-7" },
                    { id: "extension-id", url: "chrome-extension://extension-id/worker/index.js" }, resolve);
                assert.equal(accepted, true);
            });
        }
    };
}

test("content script skips hidden decoy forms and fills one visible login pair", async () => {
    const hiddenUser = field({ type: "email", name: "email", autocomplete: "username", visible: false });
    const hiddenPassword = field({ type: "password", visible: false });
    const visibleUser = field({ type: "email", name: "email", autocomplete: "username" });
    const visiblePassword = field({ type: "password", autocomplete: "current-password" });
    const context = harness([form(hiddenUser, hiddenPassword), form(visibleUser, visiblePassword)]);

    const result = await context.prepare();

    assert.equal(result.ok, true);
    assert.equal(result.reason, "FILLED");
    assert.equal(hiddenPassword.value, "");
    assert.equal(visibleUser.value, "ana");
    assert.equal(visiblePassword.value, "synthetic-secret");
});

test("content script refuses ambiguous visible username fields", async () => {
    const firstUser = field({ type: "email", name: "email", autocomplete: "username" });
    const secondUser = field({ type: "text", name: "login", autocomplete: "username" });
    const password = field({ type: "password" });
    let credentialRequested = false;
    const context = harness([form(firstUser, secondUser, password)], {
        sendMessage: async () => { credentialRequested = true; return {}; }
    });

    const result = await context.prepare();

    assert.equal(result.ok, false);
    assert.equal(result.reason, "NO_LOGIN_FORM");
    assert.equal(credentialRequested, false);
    assert.equal(password.value, "");
});

test("content script refuses fields inside an inert ancestor", async () => {
    const username = field({ type: "email", name: "email", autocomplete: "username" });
    const password = field({ type: "password" });
    const inertForm = form(username, password);
    inertForm.inert = true;
    let credentialRequested = false;
    const context = harness([inertForm], { sendMessage: async () => { credentialRequested = true; return {}; } });

    const result = await context.prepare();

    assert.equal(result.ok, false);
    assert.equal(result.reason, "NO_LOGIN_FORM");
    assert.equal(credentialRequested, false);
    assert.equal(password.value, "");
});

test("content script never writes into offscreen or near-transparent password fields and asks only for the username", async () => {
    for (const hidden of [
        field({ type: "password", rect: { left: 1500, top: 20, width: 120, height: 24 } }),
        field({ type: "password", opacity: "0.01" }),
        field({ type: "password", clipPath: "inset(100%)" })
    ]) {
        const username = field({ type: "email", name: "email", autocomplete: "username" });
        const owner = form(username, hidden);
        const requested = [];
        const context = harness([owner], { sendMessage: async message => { requested.push(message.step); return {}; } });

        const result = await context.prepare();

        // Campo de password invisível = no máximo a etapa do utilizador (a password nunca é pedida nem escrita).
        assert.equal(result.reason, "AUTHORIZATION_FAILED");
        assert.deepEqual(requested, ["USERNAME"]);
        assert.equal(hidden.value, "");
    }
});

test("content script refuses credential fields clipped out by an ancestor", async () => {
    const username = field({ type: "email", name: "email", autocomplete: "username", rect: { left: 300, top: 20, width: 120, height: 24 } });
    const password = field({ type: "password", rect: { left: 300, top: 20, width: 120, height: 24 } });
    const owner = form(username, password);
    owner.overflow = "hidden";
    owner.rect = { left: 0, top: 0, width: 100, height: 100 };
    let credentialRequested = false;
    const context = harness([owner], { sendMessage: async () => { credentialRequested = true; return {}; } });

    const result = await context.prepare();

    assert.equal(result.reason, "NO_LOGIN_FORM");
    assert.equal(credentialRequested, false);
    assert.equal(password.value, "");
});

test("content script rejects a clip-path or mask on an ancestor of the credential fields", async () => {
    for (const style of [{ clipPath: "inset(50%)" }, { maskImage: "linear-gradient(transparent, transparent)" }]) {
        const username = field({ type: "email", name: "email", autocomplete: "username" });
        const password = field({ type: "password" });
        const owner = form(username, password);
        Object.assign(owner, style);
        let credentialRequested = false;
        const context = harness([owner], { sendMessage: async () => { credentialRequested = true; return {}; } });

        const result = await context.prepare();

        assert.equal(result.reason, "NO_LOGIN_FORM");
        assert.equal(credentialRequested, false);
        assert.equal(password.value, "");
    }
});

test("content script revalidates field identity immediately before filling", async () => {
    const oldUser = field({ type: "email", name: "email", autocomplete: "username" });
    const oldPassword = field({ type: "password" });
    const original = form(oldUser, oldPassword);
    const replacementUser = field({ type: "email", name: "email", autocomplete: "username" });
    const replacementPassword = field({ type: "password" });
    const replacement = form(replacementUser, replacementPassword);
    const forms = [original];
    const context = harness(forms, {
        sendMessage: async () => {
            oldUser.isConnected = false;
            oldPassword.isConnected = false;
            forms.splice(0, 1, replacement);
            replacementUser.form = replacement;
            replacementPassword.form = replacement;
            return { ok: true, operationId, pageUrl: "https://example.com/login", username: "ana", password: "synthetic-secret" };
        }
    });

    const result = await context.prepare();

    assert.equal(result.ok, false);
    assert.equal(result.reason, "AUTHORIZATION_FAILED");
    assert.equal(oldPassword.value, "");
    assert.equal(replacementPassword.value, "");
});

test("content script stops between fields if a username handler replaces the password input", async () => {
    const username = field({ type: "email", name: "email", autocomplete: "username" });
    const password = field({ type: "password" });
    const owner = form(username, password);
    username.dispatchEvent = () => {
        password.isConnected = false;
        return true;
    };
    const context = harness([owner]);

    const result = await context.prepare();

    assert.equal(result.ok, false);
    assert.equal(result.reason, "AUTHORIZATION_FAILED");
    assert.equal(password.value, "");
});

test("injetar o content script outra vez no mesmo mundo substitui o listener em vez de o duplicar (R7-B2)", () => {
    const added = [];
    const removed = [];
    const runtime = {
        id: "extension-id",
        onMessage: { addListener: listener => added.push(listener), removeListener: listener => removed.push(listener) },
        getURL: path => `chrome-extension://extension-id/${path}`,
        sendMessage: async () => ({ ok: false })
    };
    const window = {};
    window.top = window;
    const context = { globalThis: { chrome: { runtime } }, chrome: { runtime }, document: { forms: [], documentElement: {} }, window,
        location: { protocol: "https:", href: "https://example.com/login" }, URL, setTimeout, clearTimeout, MutationObserver: undefined };
    vm.runInNewContext(source, context, { filename: "content-script.js" });
    vm.runInNewContext(source, context, { filename: "content-script.js" });
    vm.runInNewContext(source, context, { filename: "content-script.js" });
    assert.equal(added.length, 3);
    assert.deepEqual(removed, [added[0], added[1]]);
    assert.equal(removed.includes(added[2]), false);
});
