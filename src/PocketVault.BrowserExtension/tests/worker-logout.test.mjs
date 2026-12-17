// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";

test("logout cleanup completes when unregistering the save-prompt script fails", async () => {
    const originalChrome = globalThis.chrome;
    const originalFetch = globalThis.fetch;
    const sessionValues = { accessToken: "synthetic-access-token", expiresAt: Date.now() + 60_000 };
    const runtimeMessages = [];
    let messageListener;
    let closeCount = 0;
    const extensionId = "ext-id";
    const runtime = {
        id: extensionId,
        getURL: path => `chrome-extension://${extensionId}/${path}`,
        onMessage: { addListener(listener) { messageListener = listener; } },
        async getContexts() { return [{ documentUrl: this.getURL("offscreen/index.html") }]; },
        async sendMessage(message) { runtimeMessages.push(message); return { ok: false, state: "LOCKED" }; }
    };
    globalThis.fetch = async () => ({ status: 200 });
    globalThis.chrome = {
        runtime,
        storage: {
            session: {
                async setAccessLevel() {},
                async get(keys) { return Object.fromEntries(keys.filter(key => key in sessionValues).map(key => [key, sessionValues[key]])); },
                async remove(keys) { for (const key of keys) delete sessionValues[key]; }
            },
            local: { async get() { return {}; }, async set() {} }
        },
        tabs: { async query() { return []; }, async sendMessage() {}, onUpdated: { addListener() {} }, onRemoved: { addListener() {} } },
        scripting: {
            async getRegisteredContentScripts({ ids }) { return [{ id: ids[0] }]; },
            async unregisterContentScripts() { throw new Error("synthetic scripting failure"); },
            async executeScript() { return []; }
        },
        permissions: { async contains() { return true; }, onRemoved: { addListener() {} } },
        offscreen: { async createDocument() {}, async closeDocument() { closeCount++; } },
        identity: {}
    };

    try {
        await import("../src/worker/index.js?logout-regression");
        await new Promise(resolve => setImmediate(resolve));
        const response = await new Promise(resolve => {
            const keepAlive = messageListener({ protocolVersion: 1, requestId: "logout-1", type: "AUTH_LOGOUT", generation: 0 },
                { id: extensionId, url: runtime.getURL("popup/index.html") }, resolve);
            assert.equal(keepAlive, true);
        });

        assert.equal(response.ok, true);
        assert.deepEqual(sessionValues, {});
        assert.equal(runtimeMessages.some(message => message.type === "LOCK_VAULT"), true);
        assert.equal(closeCount, 1);
    } finally {
        if (originalChrome === undefined) delete globalThis.chrome;
        else globalThis.chrome = originalChrome;
        globalThis.fetch = originalFetch;
    }
});
