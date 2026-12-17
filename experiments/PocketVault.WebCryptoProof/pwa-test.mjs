// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import vm from "node:vm";
import { registerOfflinePage } from "../../src/PocketVault.Web/Client/ui/pwa.js";

// The registration: only where a service worker can exist, and never a reason to break the page.
{
    assert.equal(await registerOfflinePage({ navigator: {}, isSecureContext: true }), false, "no service worker support: nothing to register");
    assert.equal(await registerOfflinePage({ navigator: { serviceWorker: { register: () => assert.fail("must not register") } }, isSecureContext: false }), false, "plain HTTP: no registration");

    const calls = [];
    const worker = { register: async (...args) => { calls.push(args); } };
    assert.equal(await registerOfflinePage({ navigator: { serviceWorker: worker }, isSecureContext: true }), true);
    assert.deepEqual(calls, [["/sw.js", { scope: "/" }]], "one worker, at the root, controlling the whole site");

    const refused = { register: async () => { throw new Error("refused"); } };
    assert.equal(await registerOfflinePage({ navigator: { serviceWorker: refused }, isSecureContext: true }), false, "a refusal is swallowed");
}

// The worker itself, run in a sandbox with a cache that has no put(): anything beyond install caching fails here.
const source = await readFile(new URL("../../src/PocketVault.Web/wwwroot/sw.js", import.meta.url), "utf8");

function boot({ networkFails = false, existing = ["pocketvault-offline-v3", "pocketvault-offline-v2", "stale-cache", "other"] } = {}) {
    const listeners = new Map();
    const record = { added: [], opened: [], deleted: [], matched: [], fetched: [], claimed: false, skipped: false };
    const offline = { offline: true };
    const cache = { async addAll(urls) { record.added.push(...urls); } };
    const sandbox = {
        self: {
            addEventListener: (type, listener) => listeners.set(type, listener),
            skipWaiting: async () => { record.skipped = true; },
            clients: { claim: async () => { record.claimed = true; } },
            location: { origin: "https://vault.example" }
        },
        URL,
        caches: {
            open: async name => { record.opened.push(name); return cache; },
            keys: async () => existing,
            delete: async name => { record.deleted.push(name); return true; },
            match: async url => { record.matched.push(url); return offline; }
        },
        fetch: async request => { record.fetched.push(request.url); if (networkFails) throw new Error("offline"); return { network: true, url: request.url }; }
    };
    vm.runInNewContext(source, sandbox);
    return { listeners, record, offline };
}

const lifecycle = async (worker, type) => {
    let pending;
    worker.listeners.get(type)({ waitUntil: promise => { pending = promise; } });
    await pending;
};

const navigation = (worker, { url = "https://vault.example/vault", mode = "navigate", method = "GET" } = {}) => {
    let response = null;
    worker.listeners.get("fetch")({ request: { url, mode, method }, respondWith: value => { response = value; } });
    return response;
};

{
    const worker = boot();
    await lifecycle(worker, "install");
    assert.deepEqual(worker.record.opened, ["pocketvault-offline-v3"]);
    assert.deepEqual(worker.record.added, ["/offline.html", "/design-tokens.css", "/tokens.css", "/app.css"], "install caches only the offline page and its stylesheets");
    assert.equal(worker.record.skipped, true);
}

{
    const worker = boot();
    await lifecycle(worker, "activate");
    assert.deepEqual(worker.record.deleted.sort(), ["other", "pocketvault-offline-v2", "stale-cache"], "an older cache is removed, this one is kept");
    assert.equal(worker.record.claimed, true);
}

{
    // A navigation that reaches the server is handed back untouched, and nothing is cached from it.
    const worker = boot();
    const response = navigation(worker);
    assert.deepEqual(await response, { network: true, url: "https://vault.example/vault" });
    assert.deepEqual(worker.record.matched, [], "the offline page is not looked up when the network answered");
}

{
    // A navigation that cannot reach the server gets the offline page.
    const worker = boot({ networkFails: true });
    const response = navigation(worker);
    assert.deepEqual(await response, { offline: true });
    assert.deepEqual(worker.record.matched, ["/offline.html"]);
}

{
    // Everything that is not a navigation goes through the browser: the worker does not even answer.
    const worker = boot({ networkFails: true });
    for (const url of ["https://vault.example/api/vault/replica", "https://vault.example/api/auth/session", "https://vault.example/dist/assets/vault-abc12345.js", "https://vault.example/security/argon2id/dist/simd.wasm"]) {
        assert.equal(navigation(worker, { url, mode: "cors" }), null, `${url} is left to the browser`);
        assert.equal(navigation(worker, { url, mode: "same-origin" }), null);
    }
    assert.equal(navigation(worker, { mode: "navigate", method: "POST" }), null, "a form post is never answered from a cache");
    // Look-alikes of the offline page's files are not the offline page's files.
    for (const url of ["https://vault.example/tokens.css.map", "https://vault.example/app.abc123.css", "https://vault.example/x/tokens.css", "https://other.example/tokens.css"]) {
        assert.equal(navigation(worker, { url, mode: "no-cors" }), null, `${url} is left to the browser`);
    }
    assert.deepEqual(worker.record.fetched, [], "the worker fetched nothing on its own");
}

{
    // The offline page's own files come from the cache by exact path, so the page is not unstyled when the
    // server is the thing that cannot be reached.
    const worker = boot({ networkFails: true });
    for (const path of ["/design-tokens.css", "/tokens.css", "/app.css", "/offline.html"]) {
        const before = worker.record.matched.length;
        const response = navigation(worker, { url: `https://vault.example${path}`, mode: "no-cors" });
        assert.deepEqual(await response, { offline: true }, `${path} is answered from the cache`);
        assert.equal(worker.record.matched[before], path);
    }
    assert.deepEqual(worker.record.fetched, [], "and never reached for the network");
}

console.log("PWA tests passed.");
