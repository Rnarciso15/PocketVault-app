// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { createAutofillService } from "../src/worker/autofill-service.js";

const extensionId = "abcdefghijklmnopabcdefghijklmnop";
const runtime = { id: extensionId };
const entryId = "123e4567-e89b-12d3-a456-426614174000";
const record = { entryId, envelope: "opaque-envelope" };

function setup({ pageUrl = "https://example.com/login", unlocked = true, onListPage = null, serviceOptions = {}, listPage = null, readyStep } = {}) {
    let tab = { id: 7, url: pageUrl };
    let generation = 3;
    let service;
    let preparedMessage;
    let credentialDelivered = false;
    let lastReady = null;
    const offscreenRequests = [];
    const tabs = {
        async query() { return [tab]; },
        async sendMessage(tabId, message, options) {
            assert.equal(tabId, 7);
            assert.equal(options.documentId, "doc-7");
            preparedMessage = message;
            const response = await service.handleContentReady({ type: "CONTENT_FILL_READY", operationId: message.operationId, ...(readyStep === undefined ? {} : { step: readyStep }) }, {
                id: extensionId, url: pageUrl, tab: { id: tabId }, frameId: 0, documentId: "doc-7"
            });
            lastReady = response;
            credentialDelivered = response.ok === true;
            return { ok: credentialDelivered };
        }
    };
    const calls = [];
    service = createAutofillService({
        tabs,
        scripting: { async executeScript(options) { calls.push(options); return [{ frameId: 0, documentId: "doc-7" }]; } },
        runtime,
        getGeneration: () => generation,
        getVaultStatus: async () => ({ vaultStatus: unlocked ? "UNLOCKED" : "LOCKED", generation }),
        listVaults: async () => [{ vaultId: "vault-a" }],
        listVaultEntryPage: async (vaultId, cursor, options) => {
            onListPage?.(value => { tab = value; });
            return listPage ? listPage(vaultId, cursor, options) : { entries: [record], nextAfter: null, responseBytes: 128 };
        },
        sendOffscreen: async (type, fields) => {
            offscreenRequests.push({ type, fields });
            return type === "FIND_MATCHING_ENTRIES"
                ? { type: "MATCHING_ENTRIES", entries: [{ entryId, name: "Example", username: "ana", credentialHost: "example.com", requiresSubdomainConsent: false }], generation: fields.generation }
                : { type: "CREDENTIAL_FOR_FILL", credential: { entryId, username: "ana", password: "synthetic-secret" }, generation: fields.generation };
        },
        randomId: () => "00000000-0000-4000-8000-000000000001",
        ...serviceOptions
    });
    return { service, calls, offscreenRequests, get preparedMessage() { return preparedMessage; }, get lastReady() { return lastReady; }, get credentialDelivered() { return credentialDelivered; }, setTab(value) { tab = value; }, setGeneration(value) { generation = value; } };
}

test("credential search requires unlocked Web vault and an active HTTPS page", async () => {
    const context = setup();
    assert.deepEqual(await context.service.listMatchingCredentials("vault-a"), { state: "READY", entries: [{ entryId, name: "Example", username: "ana", credentialHost: "example.com", requiresSubdomainConsent: false }], pageHost: "example.com" });
    assert.deepEqual(await setup({ unlocked: false }).service.listMatchingCredentials("vault-a"), { state: "LOCKED", entries: [], pageHost: "example.com" });
    assert.deepEqual(await setup({ pageUrl: "http://example.com" }).service.listMatchingCredentials("vault-a"), { state: "UNSUPPORTED_PAGE", entries: [], pageHost: "" });
});

test("subdomain consent defaults to false and only the page hostname is exposed", async () => {
    const context = setup({ pageUrl: "https://login.example.com/path/private?token=synthetic" });
    const result = await context.service.listMatchingCredentials("vault-a", true);
    assert.equal(result.pageHost, "login.example.com");
    assert.equal(context.offscreenRequests[0].fields.allowSubdomains, true);
    assert.equal(context.offscreenRequests[0].fields.pageUrl, "https://login.example.com/path/private?token=synthetic");

    const defaultContext = setup();
    await defaultContext.service.listMatchingCredentials("vault-a");
    assert.equal(defaultContext.offscreenRequests[0].fields.allowSubdomains, false);
});

test("fill binds the explicit selection to the browser-created top-frame document", async () => {
    const context = setup();
    assert.deepEqual(await context.service.fillCredential("vault-a", entryId), { state: "FILLED" });
    assert.equal(context.calls[0].target.frameIds[0], 0);
    assert.equal(context.preparedMessage.type, "PREPARE_FILL");
    assert.equal("password" in context.preparedMessage, false);
    assert.equal(context.credentialDelivered, true);
});

test("fill preserves explicit subdomain consent through the final credential lookup", async () => {
    const context = setup();
    assert.deepEqual(await context.service.fillCredential("vault-a", entryId, true), { state: "FILLED" });
    const request = context.offscreenRequests.find(item => item.type === "GET_CREDENTIAL_FOR_FILL");
    assert.equal(request.fields.allowSubdomains, true);
});

test("content authorization requires browser sender identity and a live operation", async () => {
    const context = setup();
    const filling = context.service.fillCredential("vault-a", entryId);
    const forged = await context.service.handleContentReady({ type: "CONTENT_FILL_READY", operationId: "00000000-0000-4000-8000-000000000001" }, {
        id: "other-extension", url: "https://example.com/login", tab: { id: 7 }, frameId: 0, documentId: "doc-7"
    });
    assert.deepEqual(forged, { ok: false });
    assert.deepEqual(await filling, { state: "FILLED" });
});

test("navigation or lock invalidates the selected credential before it is returned", async () => {
    const context = setup();
    const preparing = context.service.fillCredential("vault-a", entryId);
    context.setGeneration(4);
    assert.deepEqual(await preparing, { state: "LOCKED" });
    assert.equal(context.credentialDelivered, false);
});

test("switching to another tab with the same URL invalidates the in-flight fill", async () => {
    const context = setup({ onListPage: setTab => setTab({ id: 8, url: "https://example.com/login" }) });
    assert.deepEqual(await context.service.fillCredential("vault-a", entryId), { state: "STALE" });
    const ready = await context.service.handleContentReady({ type: "CONTENT_FILL_READY", operationId: context.preparedMessage.operationId }, {
        id: extensionId, url: "https://example.com/login", tab: { id: 7 }, frameId: 0, documentId: "doc-7"
    });
    assert.deepEqual(ready, { ok: false });
});

test("credential search stops at its page cap instead of following an unbounded cursor", async () => {
    let pages = 0;
    const context = setup({
        serviceOptions: { limits: { maxPages: 1, maxBytes: 1024, deadlineMs: 1000 } },
        listPage: async () => { pages++; return { entries: [], nextAfter: `cursor-${pages}`, responseBytes: 16 }; }
    });

    assert.deepEqual(await context.service.listMatchingCredentials("vault-a"), { state: "ERROR", entries: [], pageHost: "" });
    assert.equal(pages, 1);
});

test("credential search stops when the cumulative response byte budget is exceeded", async () => {
    let pages = 0;
    const context = setup({
        serviceOptions: { limits: { maxPages: 5, maxBytes: 20, deadlineMs: 1000 } },
        listPage: async () => { pages++; return { entries: [], nextAfter: `cursor-${pages}`, responseBytes: 11 }; }
    });

    assert.deepEqual(await context.service.listMatchingCredentials("vault-a"), { state: "ERROR", entries: [], pageHost: "" });
    assert.equal(pages, 2);
});

test("credential search includes the vault-list response in its byte budget", async () => {
    let pages = 0;
    const context = setup({
        serviceOptions: {
            limits: { maxPages: 5, maxBytes: 20, deadlineMs: 1000 },
            listVaults: async ({ onBytesRead }) => { onBytesRead(21); return [{ vaultId: "vault-a" }]; }
        },
        listPage: async () => { pages++; return { entries: [], nextAfter: null, responseBytes: 1 }; }
    });

    assert.equal((await context.service.listMatchingCredentials("vault-a")).state, "ERROR");
    assert.equal(pages, 0);
});

test("credential search aborts its in-flight page request when the deadline expires", async () => {
    let requestSignal;
    const context = setup({
        serviceOptions: { limits: { maxPages: 5, maxBytes: 1024, deadlineMs: 10 } },
        listPage: async (_vaultId, _cursor, { signal }) => {
            requestSignal = signal;
            return new Promise(resolve => signal.addEventListener("abort", () => resolve({ entries: [], nextAfter: null, responseBytes: 0 }), { once: true }));
        }
    });

    assert.deepEqual(await context.service.listMatchingCredentials("vault-a"), { state: "ERROR", entries: [], pageHost: "" });
    assert.equal(requestSignal.aborted, true);
});

test("locking invalidates and aborts an in-flight credential search", async () => {
    let requestSignal;
    let started;
    const requestStarted = new Promise(resolve => { started = resolve; });
    const context = setup({
        listPage: async (_vaultId, _cursor, { signal }) => {
            requestSignal = signal;
            started();
            return new Promise(resolve => signal.addEventListener("abort", () => resolve({ entries: [], nextAfter: null, responseBytes: 0 }), { once: true }));
        }
    });

    const search = context.service.listMatchingCredentials("vault-a");
    await requestStarted;
    context.service.invalidate();

    assert.equal(requestSignal.aborted, true);
    assert.deepEqual(await search, { state: "STALE", entries: [], pageHost: "" });
});

test("fill lookup stops at the page cap and does not deliver credentials", async () => {
    let pages = 0;
    const context = setup({
        serviceOptions: { limits: { maxPages: 1, maxBytes: 1024, deadlineMs: 1000 } },
        listPage: async () => { pages++; return { entries: [], nextAfter: `cursor-${pages}`, responseBytes: 16 }; }
    });

    assert.deepEqual(await context.service.fillCredential("vault-a", entryId), { state: "STALE" });
    assert.equal(pages, 1);
    assert.equal(context.credentialDelivered, false);
});

test("locking aborts an in-flight credential fill lookup before it can return plaintext", async () => {
    let requestSignal;
    let started;
    const requestStarted = new Promise(resolve => { started = resolve; });
    const context = setup({
        listPage: async (_vaultId, _cursor, { signal }) => {
            requestSignal = signal;
            started();
            return new Promise(resolve => signal.addEventListener("abort", () => resolve({ entries: [], nextAfter: null, responseBytes: 0 }), { once: true }));
        }
    });

    const fill = context.service.fillCredential("vault-a", entryId);
    await requestStarted;
    context.service.invalidate();

    assert.equal(requestSignal.aborted, true);
    assert.deepEqual(await fill, { state: "STALE" });
    assert.equal(context.credentialDelivered, false);
});

test("ADR-0107: um pedido do menu embutido só vale se o seu separador for o ativo da janela focada", async () => {
    const context = setup();
    const entries = (await context.service.listMatchingCredentials("vault-a", false, { requiredTabId: 7 })).entries;
    assert.equal(entries.length, 1);
    const other = setup();
    assert.deepEqual(await other.service.listMatchingCredentials("vault-a", false, { requiredTabId: 99 }), { state: "UNSUPPORTED_PAGE", entries: [], pageHost: "" });
    assert.deepEqual(await other.service.fillCredential("vault-a", entryId, false, { requiredTabId: 99 }), { state: "UNSUPPORTED_PAGE" });
    assert.equal(other.calls.length, 0, "nada é injetado quando o separador do menu não é o ativo");
    assert.deepEqual(await context.service.fillCredential("vault-a", entryId, false, { requiredTabId: 7 }), { state: "FILLED" });
});


test("the worker releases only the field the login step needs", async () => {
    for (const [step, username, password] of [["USERNAME", "ana", ""], ["PASSWORD", "", "synthetic-secret"], ["FULL", "ana", "synthetic-secret"], [undefined, "ana", "synthetic-secret"]]) {
        const context = setup({ readyStep: step });
        assert.deepEqual(await context.service.fillCredential("vault-a", entryId), { state: "FILLED" });
        assert.equal(context.lastReady.username, username, `username for ${step}`);
        assert.equal(context.lastReady.password, password, `password for ${step}`);
    }
});

test("an unknown login step is refused and nothing is decrypted for it", async () => {
    const context = setup({ readyStep: "EVERYTHING" });
    await context.service.fillCredential("vault-a", entryId);
    assert.deepEqual(context.lastReady, { ok: false });
    assert.equal(context.offscreenRequests.some(item => item.type === "GET_CREDENTIAL_FOR_FILL"), false);
});
