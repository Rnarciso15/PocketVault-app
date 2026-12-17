// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { webcrypto } from "node:crypto";
import { test } from "node:test";
import { normalizeServerOrigin, exactOriginPattern, endpoint } from "../src/auth/server-origin.js";
import { createPkceClient } from "../src/auth/pkce-client.js";
import { createAccountSession, createVaultApi } from "../src/auth/account-session.js";
import { createWorkerMessageRouter } from "../src/worker/message-router.js";

const origin = "https://vault.example:8443";
const extId = "abcdefghijklmnopabcdefghijklmnop";
const redirect = `https://${extId}.chromiumapp.org/`;
const bytes = (fill) => new Uint8Array(32).fill(fill);

function harness(overrides = {}) {
    const session = {};
    const requests = [];
    const identity = {
        lastUrl: null,
        getRedirectURL: () => redirect,
        launchWebAuthFlow: async ({ url }) => {
            identity.lastUrl = url;
            const auth = new URL(url);
            return `${redirect}?code=synthetic-code&state=${auth.searchParams.get("state")}`;
        }
    };
    const permissions = {
        requested: [],
        contains: async () => false,
        request: async ({ origins }) => { permissions.requested.push(...origins); return origins[0] === exactOriginPattern(origin); }
    };
    const fetch = async (url, init = {}) => {
        requests.push({ url: String(url), init });
        if (String(url).endsWith("/connect/token")) return json({ access_token: "synthetic-access-token", token_type: "Bearer", expires_in: 1800, scope: "vault.read" });
        if (String(url).endsWith("/connect/revoke")) return { ok: true, status: 204, json: async () => ({}) };
        return json({ vaults: [] });
    };
    const deps = { identity, permissions, fetch, crypto: webcrypto, storage: { session: { async get(keys) { const requested = Array.isArray(keys) ? keys : [keys]; return Object.fromEntries(requested.filter((key) => key in session).map((key) => [key, session[key]])); }, async set(values) { Object.assign(session, values); }, async remove(keys) { for (const key of Array.isArray(keys) ? keys : [keys]) delete session[key]; }, async setAccessLevel() {} } }, runtime: { id: extId }, clientId: "pocketvault-extension", now: () => 1000, randomBytes: (() => { let fill = 1; return (length) => new Uint8Array(length).fill(fill++); })(), ...overrides };
    return { deps, session, requests, identity, permissions };
}
function json(value, status = 200) {
    const serialized = JSON.stringify(value);
    return {
        ok: status >= 200 && status < 300,
        status,
        headers: new Headers(),
        body: new ReadableStream({ start(controller) { controller.enqueue(new TextEncoder().encode(serialized)); controller.close(); } }),
        json: async () => value
    };
}

test("server origin accepts only a bare HTTPS origin and derives one exact permission", () => {
    assert.equal(normalizeServerOrigin(origin), origin);
    assert.equal(exactOriginPattern(origin), "https://vault.example:8443/*");
    for (const bad of ["http://vault.example", "https://user:pass@vault.example", "https://vault.example/path", "https://vault.example/?q=1", "https://*.example", "https://vault.example/#x"]) assert.throws(() => normalizeServerOrigin(bad));
});
test("entry pagination endpoint accepts only one canonical after cursor", () => {
    const vaultId = "123e4567-e89b-12d3-a456-426614174111";
    const cursor = "223e4567-e89b-42d3-a456-426614174000";
    assert.equal(endpoint(origin, `/api/vaults/${vaultId}/entries?after=${cursor}`), `${origin}/api/vaults/${vaultId}/entries?after=${cursor}`);
    for (const query of [
        `after=${cursor}&extra=1`,
        `after=${cursor}&after=${cursor}`,
        `after=${cursor.toUpperCase()}`,
        `after=${cursor.replace("-", "%2D")}`,
        `after=${cursor}#fragment`
    ]) assert.throws(() => endpoint(origin, `/api/vaults/${vaultId}/entries?${query}`), /INVALID_ENDPOINT/);
    assert.throws(() => endpoint(origin, `/api/account/vaults?after=${cursor}`), /INVALID_ENDPOINT/);
});
test("authorization uses CSPRNG state and verifier, S256, explicit permission, exact callback and stores token only in session storage", async () => {
    const h = harness({ now: () => 1_000 });
    const account = createAccountSession(h.deps);
    const client = createPkceClient({ ...h.deps, account });
    const result = await client.beginAuthorization({ serverOrigin: origin });
    assert.deepEqual(result, { status: "AUTHENTICATED", expiresAt: 1_801_000 });
    assert.equal(await account.getAccessToken(), "synthetic-access-token");
    assert.deepEqual(Object.keys(h.session).sort(), ["accessToken", "expiresAt"].sort());
    const authUrl = new URL(h.identity.lastUrl);
    assert.equal(authUrl.origin, origin);
    assert.equal(authUrl.pathname, "/connect/authorize");
    assert.equal(authUrl.searchParams.get("code_challenge_method"), "S256");
    assert.deepEqual(h.permissions.requested, ["https://vault.example:8443/*"]);
    const verifierExpected = Buffer.from(bytes(3)).toString("base64url");
    const digestExpected = await webcrypto.subtle.digest("SHA-256", new TextEncoder().encode(verifierExpected));
    assert.equal(authUrl.searchParams.get("code_challenge"), Buffer.from(digestExpected).toString("base64url"));
    const verifier = (await h.requests.find((x) => x.url.endsWith("/connect/token"))?.init.body);
    assert.equal(new URLSearchParams(verifier).get("redirect_uri"), redirect);
    const tokenRequest = h.requests.find((x) => x.url.endsWith("/connect/token"));
    assert.equal(new URLSearchParams(tokenRequest.init.body).get("grant_type"), "authorization_code");
    assert.ok(new URLSearchParams(tokenRequest.init.body).get("code_verifier"));
    assert.equal(tokenRequest.init.credentials, "omit");
    assert.equal(tokenRequest.init.cache, "no-store");
});

test("popup authorization split keeps verifier in trusted session storage and consumes callback once", async () => {
    const h = harness({ now: () => 1_000 });
    const account = createAccountSession(h.deps);
    const client = createPkceClient({ ...h.deps, account });
    const prepared = await client.prepareAuthorization({ serverOrigin: origin });
    assert.match(prepared.operationId, /^[A-Za-z0-9_-]{16,64}$/);
    const authorizationUrl = new URL(prepared.authorizationUrl);
    assert.equal(authorizationUrl.origin, origin);
    assert.equal(authorizationUrl.pathname, "/connect/authorize");
    assert.equal(Object.keys(h.session).length, 1);
    const verifier = h.session.pendingAuthPkce.verifier;
    assert.equal(verifier.length, 43);
    assert.equal(prepared.authorizationUrl.includes(verifier), false);
    const redirectUrl = `${redirect}?code=synthetic-code&state=${authorizationUrl.searchParams.get("state")}`;
    assert.deepEqual(await client.completeAuthorization({ operationId: prepared.operationId, redirectUrl }), { status: "AUTHENTICATED", expiresAt: 1_801_000 });
    assert.deepEqual(Object.keys(h.session).sort(), ["accessToken", "expiresAt"].sort());
    const tokenRequest = h.requests.find(request => request.url.endsWith("/connect/token"));
    assert.equal(new URLSearchParams(tokenRequest.init.body).get("code_verifier"), verifier);
    await assert.rejects(client.completeAuthorization({ operationId: prepared.operationId, redirectUrl }), /AUTHORIZATION_FAILED/);
    assert.equal(h.requests.filter(request => request.url.endsWith("/connect/token")).length, 1);
});

test("PKCE exchange rejects malformed callback, wrong redirect and state without token exchange", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    const client = createPkceClient({ ...h.deps, account });
    for (const url of ["https://evil.test/?code=x&state=s", `${redirect}?code=x&state=wrong`, `${redirect}?error=access_denied&state=s`, `${redirect}?code=x&state=s&state=other`, `${redirect}?code=&state=s`]) await assert.rejects(client.exchangeAuthorizationCode({ redirectUrl: url, expectedState: "s", verifier: "v" }));
    assert.equal(h.requests.length, 0);
});

test("PKCE callback with URL userinfo is not an exact Chromium redirect", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    const client = createPkceClient({ ...h.deps, account });
    const state = "synthetic-state-0123456789";
    const callback = `https://user:pass@${extId}.chromiumapp.org/?code=synthetic-code&state=${state}`;
    await assert.rejects(client.exchangeAuthorizationCode({ redirectUrl: callback, expectedState: state, verifier: Buffer.from(bytes(2)).toString("base64url"), serverOrigin: origin }));
    assert.equal(h.requests.length, 0);
});

test("authorization cancellation and denied origin permission fail without token or network activity", async () => {
    const h = harness({ permissions: { contains: async () => false, request: async () => false } });
    const account = createAccountSession(h.deps);
    const client = createPkceClient({ ...h.deps, account });
    await assert.rejects(client.beginAuthorization({ serverOrigin: origin }));
    assert.equal(h.requests.length, 0);
    assert.deepEqual(h.session, {});
});

test("user cancellation of the dedicated authorization page returns a generic failure", async () => {
    const h = harness({ identity: { getRedirectURL: () => redirect, launchWebAuthFlow: async () => { throw new Error("cancelled"); } } });
    const account = createAccountSession(h.deps);
    const client = createPkceClient({ ...h.deps, account });
    await assert.rejects(client.beginAuthorization({ serverOrigin: origin }), /AUTHORIZATION_CANCELLED/);
    assert.equal(h.requests.length, 0);
    assert.deepEqual(h.session, {});
});

test("malformed, expired and 401 token responses remain signed out", async () => {
    for (const response of [json({ access_token: "x", token_type: "MAC", expires_in: 1800, scope: "vault.read" }), json({ access_token: "x", token_type: "Bearer", expires_in: 0, scope: "vault.read" }), json({}, 401)]) {
        const h = harness({ fetch: async () => response });
        const account = createAccountSession(h.deps);
        const client = createPkceClient({ ...h.deps, account });
        await assert.rejects(client.beginAuthorization({ serverOrigin: origin }));
        assert.equal(await account.getAccessToken(), null);
    }
});

test("logout locks locally and clears session before best-effort revoke", async () => {
    const h = harness();
    let clearedBeforeRevoke = false;
    h.deps.fetch = async (url) => {
        if (String(url).endsWith("/connect/revoke")) { clearedBeforeRevoke = Object.keys(h.session).length === 0; throw new Error("network"); }
        return json({});
    };
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 1_000_000);
    await account.logout({ revoke: true, serverOrigin: origin });
    assert.equal(clearedBeforeRevoke, true);
    assert.equal(await account.getAccessToken(), null);
});

test("logout waits for a pending token write and removes it before a new worker can restore it", async () => {
    const h = harness();
    const sessionStore = h.deps.storage.session;
    const originalSet = sessionStore.set;
    let signalSetStarted;
    const setStarted = new Promise((resolve) => { signalSetStarted = resolve; });
    let finishSet;
    sessionStore.set = (values) => new Promise((resolve) => {
        finishSet = async () => { await originalSet(values); resolve(); };
        signalSetStarted();
    });
    const account = createAccountSession(h.deps);
    await account.initialize();

    const pendingWrite = account.storeAccessToken("synthetic-access-token", 20_000);
    await setStarted;
    let logoutFinished = false;
    const logout = account.logout().then(() => { logoutFinished = true; });
    await Promise.resolve();
    assert.equal(logoutFinished, false);

    await finishSet();
    await assert.rejects(pendingWrite, /AUTHORIZATION_CANCELLED/);
    await logout;
    const restartedWorker = createAccountSession(h.deps);
    assert.deepEqual(await restartedWorker.initialize(), { status: "SIGNED_OUT" });
    assert.deepEqual(h.session, {});
});

test("OAuth token response completing after logout cannot restore the stale session", async () => {
    const h = harness();
    const requests = [];
    let finishTokenResponse;
    let signalTokenRequest;
    const tokenRequestStarted = new Promise((resolve) => { signalTokenRequest = resolve; });
    h.deps.fetch = async (url, init) => {
        requests.push({ url: String(url), init });
        if (String(url).endsWith("/connect/token")) {
            signalTokenRequest();
            return new Promise((resolve) => { finishTokenResponse = () => resolve(json({ access_token: "synthetic-access-token", token_type: "Bearer", expires_in: 1800, scope: "vault.read" })); });
        }
        if (String(url).endsWith("/connect/revoke")) return { ok: true, status: 204 };
        return json({});
    };
    const account = createAccountSession(h.deps);
    const client = createPkceClient({ ...h.deps, account });

    const authorization = client.beginAuthorization({ serverOrigin: origin });
    await tokenRequestStarted;
    await account.logout();
    finishTokenResponse();

    await assert.rejects(authorization, /AUTHORIZATION_CANCELLED/);
    assert.deepEqual(requests.map((request) => request.url), [`${origin}/connect/token`, `${origin}/connect/revoke`]);
    assert.equal(new URLSearchParams(requests[1].init.body).get("token"), "synthetic-access-token");
    assert.equal(requests[1].init.headers["Content-Type"], "application/x-www-form-urlencoded");
    assert.equal(requests[1].init.method, "POST");
    const restartedWorker = createAccountSession(h.deps);
    assert.deepEqual(await restartedWorker.initialize(), { status: "SIGNED_OUT" });
    assert.deepEqual(h.session, {});
});

test("logout closes the token-read race before an authorized request can start", async () => {
    const h = harness();
    const requests = [];
    h.deps.fetch = async (url) => { requests.push(String(url)); return json({ vaults: [] }); };
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    const sessionStore = h.deps.storage.session;
    const originalGet = sessionStore.get;
    let finishRead;
    let reads = 0;
    sessionStore.get = async (keys) => {
        reads++;
        if (reads === 1) return new Promise((resolve) => { finishRead = () => resolve({ accessToken: "synthetic-access-token", expiresAt: 20_000 }); });
        return originalGet(keys);
    };
    const fetchImpl = async (url) => { requests.push(String(url)); return json({ vaults: [] }); };
    const api = createVaultApi({ account, fetch: fetchImpl, serverOrigin: origin });
    const pendingRead = api.listVaults();
    const logout = account.logout({ revoke: true, serverOrigin: origin });
    assert.equal(await account.getAccessToken(), null);
    finishRead();
    await assert.rejects(pendingRead);
    await logout;
    assert.deepEqual(requests, [`${origin}/connect/revoke`]);
});

test("session is restricted to trusted contexts, expires on worker restart, and never refreshes", async () => {
    const h = harness();
    let accessLevel;
    h.deps.storage.session.setAccessLevel = async (options) => { accessLevel = options.accessLevel; };
    const firstWorker = createAccountSession(h.deps);
    await firstWorker.initialize();
    await firstWorker.storeAccessToken("synthetic-access-token", 2_000);
    const restartedWorker = createAccountSession(h.deps);
    assert.deepEqual(await restartedWorker.initialize(), { status: "AUTHENTICATED", expiresAt: 2_000 });
    assert.equal(accessLevel, "TRUSTED_CONTEXTS");
    const expiredWorker = createAccountSession({ ...h.deps, now: () => 2_000 });
    assert.deepEqual(await expiredWorker.initialize(), { status: "SIGNED_OUT" });
    assert.deepEqual(h.session, {});
    assert.equal(h.requests.length, 0);
});

test("vault API sends Bearer only from worker, clears expired token on 401, and returns only live vault data", async () => {
    const h = harness();
    let response = json({ vaults: ["123e4567-e89b-12d3-a456-426614174000", "not-a-vault-id"] });
    h.deps.fetch = async (url, init) => { h.requests.push({ url: String(url), init }); return response; };
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    const api = createVaultApi({ account, fetch: h.deps.fetch, serverOrigin: origin });
    const vaults = await api.listVaults();
    assert.deepEqual(vaults, [{ vaultId: "123e4567-e89b-12d3-a456-426614174000" }]);
    assert.equal(h.requests[0].init.headers.Authorization, "Bearer synthetic-access-token");
    assert.equal(h.requests[0].init.credentials, "omit");
    response = json({ error: "unauthorized" }, 401);
    await assert.rejects(api.getVaultHeader("123e4567-e89b-12d3-a456-426614174000"));
    assert.equal(await account.getAccessToken(), null);
    assert.deepEqual(h.session, {});
});

test("vault API rejects an oversized chunked vault list before parsing JSON", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    await account.storeAccessToken("synthetic-access-token", 20_000);
    const payload = JSON.stringify({ vaults: [] }).padEnd(1_100_001, " ");
    let parsed = false;
    const response = {
        ok: true,
        status: 200,
        headers: new Headers(),
        body: new ReadableStream({
            start(controller) {
                controller.enqueue(new TextEncoder().encode(payload.slice(0, 700_000)));
                controller.enqueue(new TextEncoder().encode(payload.slice(700_000)));
                controller.close();
            }
        }),
        async json() { parsed = true; return JSON.parse(payload); }
    };
    const api = createVaultApi({ account, fetch: async () => response, serverOrigin: origin });

    await assert.rejects(api.listVaults(), /INVALID_SERVER_RESPONSE/);
    assert.equal(parsed, false);
});

test("vault API rejects a declared oversized header response before reading its body", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    let read = false;
    let cancelled = false;
    const response = {
        ok: true,
        status: 200,
        headers: new Headers({ "content-length": "1100001" }),
        body: new ReadableStream({
            pull() { read = true; },
            cancel() { cancelled = true; }
        }, { highWaterMark: 0 }),
        async json() { throw new Error("must not parse"); }
    };
    const api = createVaultApi({ account, fetch: async () => response, serverOrigin: origin });

    await assert.rejects(api.getVaultHeader("123e4567-e89b-12d3-a456-426614174000"), /INVALID_SERVER_RESPONSE/);
    assert.equal(read, false);
    assert.equal(cancelled, true);
});

test("vault header endpoint rejects arbitrary vault IDs and network failures are not queued or retried", async () => {
    const h = harness({ fetch: async () => { h.requests.push({}); throw new Error("network"); } });
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    const api = createVaultApi({ account, fetch: h.deps.fetch, serverOrigin: origin });
    await assert.rejects(api.getVaultHeader("/api/account/vaults"));
    await assert.rejects(api.listVaults());
    assert.equal(h.requests.length, 1);
});

test("worker prepares from a live header before acknowledging and forwards password without another network request", async () => {
    const h = harness();
    const calls = [];
    h.deps.fetch = async (url, init) => {
        h.requests.push({ url: String(url), init });
        if (String(url).endsWith("/api/account/vaults")) return json({ vaults: ["123e4567-e89b-12d3-a456-426614174000"] });
        if (String(url).endsWith("/api/vaults/123e4567-e89b-12d3-a456-426614174000/header")) return json({ vaultId: "123e4567-e89b-12d3-a456-426614174000", header: "synthetic-ciphertext" });
        throw new Error("unexpected endpoint");
    };
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    const api = createVaultApi({ account, fetch: h.deps.fetch, serverOrigin: origin });
    let generation = 0;
    const router = createWorkerMessageRouter({
        runtime: { id: extId, getURL: (path) => `chrome-extension://${extId}/${path}` },
        randomBytes: () => new Uint8Array(16).fill(11), getGeneration: () => generation,
        handlers: {
            LIST_VAULTS: () => api.listVaults(),
            PREPARE_VAULT_UNLOCK: async (message) => {
                const header = await api.getVaultHeader(message.vaultId);
                calls.push({ ...message, header });
                return { type: "VAULT_PREPARED", operationId: message.operationId, generation, expiresAt: message.expiresAt };
            },
            VAULT_UNLOCK: async (message) => { calls.push(message.password); return { ok: true, state: "UNLOCKED" }; }
        }
    });
    const sender = { id: extId, url: `chrome-extension://${extId}/popup/index.html` };
    const base = { protocolVersion: 1, requestId: "req_auth_01" };
    const vaults = await router({ ...base, type: "LIST_VAULTS" }, sender);
    assert.deepEqual(vaults.vaults, [{ vaultId: "123e4567-e89b-12d3-a456-426614174000" }]);
    const prepared = await router({ ...base, requestId: "req_auth_02", type: "PREPARE_VAULT_UNLOCK", vaultId: "123e4567-e89b-12d3-a456-426614174000" }, sender);
    assert.equal(prepared.type, "VAULT_PREPARED");
    assert.equal(JSON.stringify(prepared).includes("synthetic-ciphertext"), false);
    assert.equal(calls[0].header.includes("synthetic-ciphertext"), true);
    const networkCalls = h.requests.length;
    const unlocked = await router({ ...base, requestId: "req_auth_03", type: "VAULT_UNLOCK", operationId: prepared.operationId, generation: prepared.generation, password: "synthetic-password" }, sender);
    assert.equal(unlocked.type, "VAULT_UNLOCKED");
    assert.equal(h.requests.length, networkCalls);
    assert.equal(calls[1], "synthetic-password");
});

test("a superseded or stale-generation header fetch cannot reach offscreen", async () => {
    let finishOld;
    let finishThird;
    let generation = 0;
    let offscreenPreparations = 0;
    const router = createWorkerMessageRouter({
        runtime: { id: extId, getURL: (path) => `chrome-extension://${extId}/${path}` },
        randomBytes: (() => { let value = 1; return () => new Uint8Array(16).fill(value++); })(),
        getGeneration: () => generation, invalidateGeneration: () => { generation++; },
        handlers: {
            PREPARE_VAULT_UNLOCK: async (message, control) => {
                if (message.vaultId === "vault-a") await new Promise((resolve) => { finishOld = resolve; });
                if (message.vaultId === "vault-c") await new Promise((resolve) => { finishThird = resolve; });
                if (!control.isCurrent()) throw new Error("STALE");
                offscreenPreparations++;
                return { type: "VAULT_PREPARED", operationId: message.operationId, generation: message.generation, expiresAt: message.expiresAt };
            },
            LOCK: async () => ({})
        }
    });
    const sender = { id: extId, url: `chrome-extension://${extId}/popup/index.html` };
    const make = (requestId, vaultId) => ({ protocolVersion: 1, requestId, type: "PREPARE_VAULT_UNLOCK", vaultId });
    const old = router(make("stale_prepare_a", "vault-a"), sender);
    const current = await router(make("stale_prepare_b", "vault-b"), sender);
    finishOld();
    assert.equal((await old).ok, false);
    assert.equal(current.type, "VAULT_PREPARED");
    assert.equal(offscreenPreparations, 1);

    const pending = router(make("stale_prepare_c", "vault-c"), sender);
    await router({ protocolVersion: 1, requestId: "stale_prepare_lock", type: "LOCK", generation }, sender);
    finishThird();
    assert.equal((await pending).ok, false);
    assert.equal(offscreenPreparations, 1);
});


test("vault entry page is bounded to one opaque envelope and rejects malformed records", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    const entryId = "223e4567-e89b-42d3-a456-426614174000";
    let responsePayload = { entries: [{ recordId: entryId, envelope: "AQIDBA" }], nextAfter: entryId };
    h.deps.fetch = async (url, init) => {
        h.requests.push({ url: String(url), init });
        return json(responsePayload);
    };
    const api = createVaultApi({ account, fetch: h.deps.fetch, serverOrigin: origin });
    const page = await api.listVaultEntryPage("123e4567-e89b-12d3-a456-426614174000");
    assert.deepEqual(page, { entries: [{ entryId, envelope: "AQIDBA" }], nextAfter: entryId, responseBytes: Buffer.byteLength(JSON.stringify(responsePayload)) });
    assert.equal(h.requests[0].url, `${origin}/api/vaults/123e4567-e89b-12d3-a456-426614174000/entries`);
    assert.equal(h.requests[0].init.headers.Authorization, "Bearer synthetic-access-token");

    responsePayload = { entries: [], nextAfter: null };
    const nextPage = await api.listVaultEntryPage("123e4567-e89b-12d3-a456-426614174000", entryId);
    assert.deepEqual(nextPage, { entries: [], nextAfter: null, responseBytes: Buffer.byteLength(JSON.stringify(responsePayload)) });
    assert.equal(h.requests[1].url, `${origin}/api/vaults/123e4567-e89b-12d3-a456-426614174000/entries?after=${encodeURIComponent(entryId)}`);

    responsePayload = { entries: [{ recordId: entryId, envelope: "AQIDBA" }, { recordId: entryId, envelope: "AQIDBA" }] };
    await assert.rejects(api.listVaultEntryPage("123e4567-e89b-12d3-a456-426614174000"), /INVALID_SERVER_RESPONSE/);
    await assert.rejects(api.listVaultEntryPage("123e4567-e89b-12d3-a456-426614174000", "not-a-guid"), /INVALID_CURSOR/);
});

test("vault entry page rejects a response above its fixed base64url envelope bound", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    const payload = JSON.stringify({ entries: [] }).padEnd(1_500_001, " ");
    const response = {
        ok: true, status: 200, headers: new Headers(),
        body: new ReadableStream({ start(controller) { controller.enqueue(new TextEncoder().encode(payload)); controller.close(); } })
    };
    const api = createVaultApi({ account, fetch: async () => response, serverOrigin: origin });
    await assert.rejects(api.listVaultEntryPage("123e4567-e89b-12d3-a456-426614174000"), /INVALID_SERVER_RESPONSE/);
});

test("vault entry page passes cancellation through to fetch", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    let signal;
    let started;
    const requestStarted = new Promise(resolve => { started = resolve; });
    const api = createVaultApi({ account, serverOrigin: origin, fetch: async (_url, init) => {
        signal = init.signal;
        started();
        return new Promise((_resolve, reject) => signal.addEventListener("abort", () => reject(new Error("ABORTED")), { once: true }));
    } });
    const controller = new AbortController();
    const page = api.listVaultEntryPage("123e4567-e89b-12d3-a456-426614174000", null, { signal: controller.signal });
    await requestStarted;
    assert.ok(signal instanceof AbortSignal);
    assert.equal(signal.aborted, false);
    controller.abort();
    await assert.rejects(page, /ABORTED/);
    assert.equal(signal.aborted, true);
});

test("vault API cancellation aborts pending network reads when the vault session is invalidated", async () => {
    const h = harness();
    const account = createAccountSession(h.deps);
    await account.initialize();
    await account.storeAccessToken("synthetic-access-token", 20_000);
    let receivedSignal;
    let rejectFetch;
    const api = createVaultApi({
        account,
        fetch: (_url, init) => {
            receivedSignal = init.signal;
            return new Promise((_resolve, reject) => {
                rejectFetch = reject;
                init.signal.addEventListener("abort", () => reject(new DOMException("Aborted", "AbortError")), { once: true });
            });
        },
        serverOrigin: origin
    });

    const pending = api.listVaults();
    await new Promise((resolve) => setImmediate(resolve));
    assert.ok(receivedSignal instanceof AbortSignal);
    api.cancelPending();
    await assert.rejects(pending, { name: "AbortError" });
    assert.equal(receivedSignal.aborted, true);
    assert.equal(typeof rejectFetch, "function");
});
