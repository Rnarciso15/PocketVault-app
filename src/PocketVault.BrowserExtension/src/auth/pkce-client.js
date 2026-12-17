// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { endpoint, exactOriginPattern, normalizeServerOrigin } from "./server-origin.js";

const FAILED = "AUTHORIZATION_FAILED";
const ACCESS_DENIED = "AUTHORIZATION_CANCELLED";
const PENDING_KEY = "pendingAuthPkce";
const PENDING_TTL_MS = 5 * 60_000;

export function createPkceClient({ identity, permissions, storage, fetch: fetchImpl = globalThis.fetch, crypto: cryptoImpl = globalThis.crypto, runtime, clientId, account, now = () => Date.now(), randomBytes = (length) => cryptoImpl.getRandomValues(new Uint8Array(length)) }) {
    if (!identity || !permissions || !storage?.session || !account || !runtime?.id || typeof clientId !== "string" || !clientId.trim()) throw new TypeError("AUTH_CONFIGURATION_MISSING");
    let pendingQueue = Promise.resolve();

    function serializePending(operation) {
        const result = pendingQueue.then(operation, operation);
        pendingQueue = result.catch(() => {});
        return result;
    }

    async function ensurePermission(origin) {
        const origins = [exactOriginPattern(origin)];
        if (await permissions.contains({ origins })) return;
        if (!await permissions.request({ origins })) throw new Error(ACCESS_DENIED);
    }

    function randomB64Url(length) {
        const bytes = randomBytes(length);
        if (!(bytes instanceof Uint8Array) || bytes.length !== length) throw new Error("CSPRNG_UNAVAILABLE");
        let binary = "";
        for (const byte of bytes) binary += String.fromCharCode(byte);
        return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");
    }

    async function challengeFor(verifier) {
        const digest = await cryptoImpl.subtle.digest("SHA-256", new TextEncoder().encode(verifier));
        let binary = "";
        for (const byte of new Uint8Array(digest)) binary += String.fromCharCode(byte);
        return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");
    }

    function parseCallback(redirectUrl, expectedRedirect, expectedState) {
        if (typeof redirectUrl !== "string" || typeof expectedState !== "string" || expectedState.length < 8) throw new Error(FAILED);
        let returned;
        try { returned = new URL(redirectUrl); } catch { throw new Error(FAILED); }
        const queryIndex = redirectUrl.indexOf("?");
        const rawRedirect = queryIndex < 0 ? redirectUrl : redirectUrl.slice(0, queryIndex);
        if (rawRedirect !== expectedRedirect || returned.username || returned.password || returned.origin + returned.pathname !== expectedRedirect || returned.hash || [...returned.searchParams.keys()].some((key) => !["code", "state", "error", "error_description"].includes(key))) throw new Error(FAILED);
        if (returned.searchParams.getAll("state").length !== 1 || returned.searchParams.get("state") !== expectedState) throw new Error(FAILED);
        if (returned.searchParams.has("error")) {
            if (returned.searchParams.getAll("error").length !== 1 || returned.searchParams.has("code")) throw new Error(FAILED);
            throw new Error(ACCESS_DENIED);
        }
        if (returned.searchParams.has("error_description") || returned.searchParams.size !== 2 || returned.searchParams.getAll("code").length !== 1 || !returned.searchParams.get("code")) throw new Error(FAILED);
        return returned.searchParams.get("code");
    }

    function revokeIssuedToken(origin, token) {
        try {
            void Promise.resolve(fetchImpl(endpoint(origin, "/connect/revoke"), {
                method: "POST", credentials: "omit", cache: "no-store", headers: { "Content-Type": "application/x-www-form-urlencoded" }, body: new URLSearchParams({ token })
            })).catch(() => {});
        } catch { /* A revogação é best effort; a sessão local continua recusada. */ }
    }

    async function exchangeAuthorizationCodeForAttempt({ redirectUrl, expectedState, verifier, serverOrigin, redirectUri, code: suppliedCode, scope = "vault.read" }, generation) {
        const origin = normalizeServerOrigin(serverOrigin);
        const expectedRedirect = redirectUri ?? identity.getRedirectURL();
        if (expectedRedirect !== identity.getRedirectURL() || typeof verifier !== "string" || !/^[A-Za-z0-9_-]{43,128}$/.test(verifier)) throw new Error(FAILED);
        const code = suppliedCode ?? parseCallback(redirectUrl, expectedRedirect, expectedState);
        const response = await fetchImpl(endpoint(origin, "/connect/token"), {
            method: "POST", credentials: "omit", cache: "no-store", headers: { "Content-Type": "application/x-www-form-urlencoded", Accept: "application/json" },
            body: new URLSearchParams({ grant_type: "authorization_code", code, client_id: clientId, redirect_uri: expectedRedirect, code_verifier: verifier })
        });
        if (!response.ok) throw new Error(FAILED);
        let payload;
        try { payload = await response.json(); } catch { throw new Error(FAILED); }
        if (!["vault.read", "vault.read vault.entries.write"].includes(scope)
            || typeof payload?.access_token !== "string" || !payload.access_token || payload.token_type !== "Bearer" || payload.scope !== scope || !Number.isSafeInteger(payload.expires_in) || payload.expires_in < 1 || payload.expires_in > (scope === "vault.read" ? 1800 : 300)) throw new Error(FAILED);
        try {
            return await account.storeAccessToken(payload.access_token, now() + payload.expires_in * 1000, generation, scope);
        } catch (error) {
            revokeIssuedToken(origin, payload.access_token);
            throw error;
        }
    }

    async function exchangeAuthorizationCode(options) {
        const generation = account.beginAuthorizationAttempt();
        return exchangeAuthorizationCodeForAttempt(options, generation);
    }

    async function prepareAuthorization({ serverOrigin, entryWrites = false }) {
        const generation = account.beginAuthorizationAttempt();
        const origin = normalizeServerOrigin(serverOrigin);
        await ensurePermission(origin);
        const redirectUri = identity.getRedirectURL();
        if (typeof redirectUri !== "string" || redirectUri !== `https://${runtime.id}.chromiumapp.org/`) throw new Error(FAILED);
        const operationId = randomB64Url(16);
        const state = randomB64Url(32);
        const verifier = randomB64Url(32);
        const challenge = await challengeFor(verifier);
        const url = new URL(endpoint(origin, "/connect/authorize"));
        const scope = entryWrites === true ? "vault.read vault.entries.write" : "vault.read";
        for (const [key, value] of Object.entries({ client_id: clientId, redirect_uri: redirectUri, response_type: "code", scope, state, code_challenge: challenge, code_challenge_method: "S256" })) url.searchParams.set(key, value);
        const expiresAt = now() + PENDING_TTL_MS;
        await serializePending(() => storage.session.set({ [PENDING_KEY]: { operationId, state, verifier, serverOrigin: origin, redirectUri, generation, expiresAt, scope } }));
        return { operationId, authorizationUrl: url.href, expiresAt };
    }

    async function completeAuthorization({ operationId, redirectUrl }) {
        const pending = await serializePending(async () => {
            const stored = await storage.session.get([PENDING_KEY]);
            const record = stored?.[PENDING_KEY];
            if (!record || record.operationId !== operationId || record.expiresAt <= now()) {
                if (record?.expiresAt <= now()) await storage.session.remove([PENDING_KEY]);
                throw new Error(FAILED);
            }
            await storage.session.remove([PENDING_KEY]);
            return record;
        });
        return exchangeAuthorizationCodeForAttempt({ redirectUrl, expectedState: pending.state, verifier: pending.verifier, serverOrigin: pending.serverOrigin, redirectUri: pending.redirectUri, scope: pending.scope ?? "vault.read" }, pending.generation);
    }

    async function cancelAuthorization(operationId = null) {
        await serializePending(async () => {
            if (operationId === null) { await storage.session.remove([PENDING_KEY]); return; }
            const stored = await storage.session.get([PENDING_KEY]);
            if (stored?.[PENDING_KEY]?.operationId === operationId) await storage.session.remove([PENDING_KEY]);
        });
    }

    async function beginAuthorization({ serverOrigin }) {
        const prepared = await prepareAuthorization({ serverOrigin });
        let redirectUrl;
        try { redirectUrl = await identity.launchWebAuthFlow({ url: prepared.authorizationUrl, interactive: true }); }
        catch { await cancelAuthorization(prepared.operationId); throw new Error(ACCESS_DENIED); }
        if (typeof redirectUrl !== "string") { await cancelAuthorization(prepared.operationId); throw new Error(ACCESS_DENIED); }
        return completeAuthorization({ operationId: prepared.operationId, redirectUrl });
    }

    return { beginAuthorization, prepareAuthorization, completeAuthorization, cancelAuthorization, exchangeAuthorizationCode };
}
