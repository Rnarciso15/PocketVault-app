// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { access } from "node:fs/promises";
import { spawn, spawnSync } from "node:child_process";
import { cp, mkdir, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { createServer as createHttpsServer } from "node:https";
import { tmpdir } from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { fileURLToPath } from "node:url";
import { createSyntheticUnlockFixture, decodeHex } from "../../../experiments/PocketVault.ExtensionSpike/src/fixture.js";
import { encryptVaultEntryWithCryptoKey } from "../../PocketVault.BrowserCore/src/records/vault-entry-encryption.js";
import { ENTRY_WRITE_SCOPE } from "../src/auth/entry-upload.js";

const projectRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const repositoryRoot = path.resolve(projectRoot, "../..");
const outputRoot = path.join(projectRoot, "dist");
const openssl = "C:/Program Files/Git/usr/bin/openssl.exe";
const browsers = [
    ["chrome", "C:/Program Files/Google/Chrome/Application/chrome.exe", "cdp"],
    ["edge", "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe", "cdp"]
];
const requestedBrowser = process.argv.find(value => value.startsWith("--browser="))?.slice("--browser=".length);
const screenshotsOnly = process.argv.includes("--screenshots-only");
const savePromptE2E = process.argv.includes("--save-prompt-e2e");
// ADR-0107: ícone do PocketVault nos campos de login (menu em iframe), com o cofre sintético real e páginas HTTPS sintéticas.
const inlineIconE2E = process.argv.includes("--inline-icon-e2e");
const colorScheme = process.argv.includes("--dark-theme") ? "dark" : "light";
// Idioma da interface do browser descartável (a extensão segue-o): pt-PT por omissão, en-GB para validar o inglês.
const uiLanguage = process.argv.find(value => value.startsWith("--ui-lang="))?.slice("--ui-lang=".length) ?? "pt-PT";
const evidenceDirectory = process.argv.find(value => value.startsWith("--evidence-dir="))?.slice("--evidence-dir=".length);
// Textos esperados no popup, lidos de _locales para o idioma pedido (pt-PT por omissão).
const popupText = JSON.parse(await readFile(path.join(projectRoot, "_locales", uiLanguage.toLowerCase().startsWith("en") ? "en" : "pt_PT", "messages.json"), "utf8"));
const popupLabel = key => popupText[key].message;
const selectedBrowsers = [];
let fakeApiRequests = [];
let fakeApiResponses = [];
let syntheticEntryPageCount = 0;
let syntheticTerminalPageCount = 0;
let activeEntryResponseBarrier = null;
let fakeBehavior = null;
for (const browser of browsers) if ((!requestedBrowser || requestedBrowser === browser[0]) && await access(browser[1]).then(() => true, () => false)) selectedBrowsers.push(browser);
if (!selectedBrowsers.length && requestedBrowser !== "chromium") throw new Error("No supported browser was selected for the extension E2E test.");

function base64Url(bytes) { return Buffer.from(bytes).toString("base64url"); }
function sanitizeDiagnostic(value) {
    return String(value)
        .replace(/([?&](?:code|state)=)[^&\s"'\\]+/gi, "$1[redacted]")
        .replace(/(authorization\s*:\s*bearer\s+)[^\s"'\\]+/gi, "$1[redacted]")
        .replace(/SYNTHETIC-ONLY[^ ;,}]*/g, "[synthetic secret redacted]");
}
function json(response, value, status = 200) {
    if (response.destroyed) return;
    response.writeHead(status, { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store" });
    response.end(JSON.stringify(value));
}

function armEntryResponseBarrier() {
    let signalReached;
    let releaseResponse;
    const requestReached = new Promise(resolve => { signalReached = resolve; });
    const responseReleased = new Promise(resolve => { releaseResponse = resolve; });
    activeEntryResponseBarrier = { signalReached, responseReleased, releaseResponse };
    return { requestReached, release: releaseResponse };
}

async function waitForSignal(signal, description, timeoutMs = 20_000) {
    let timeout;
    try {
        return await Promise.race([
            signal,
            new Promise((_, reject) => { timeout = setTimeout(() => reject(new Error(`Timed out waiting for ${description}`)), timeoutMs); })
        ]);
    } finally { clearTimeout(timeout); }
}

async function createSyntheticVault(origin, fixture) {
    const vaultId = "00112233-4455-6677-8899-aabbccddeeff";
    const records = [
        { id: "2cbf7468-927d-457d-a842-1828a7fe0087", name: "Conta sintética de teste", username: "ana.synthetic@example.test", password: "SYNTHETIC-ONLY-password-42!", url: `${origin}/login` },
        { id: "3cbf7468-927d-457d-a842-1828a7fe0088", name: "Conta semelhante", username: "ana.synthetic+backup@example.test", password: "SYNTHETIC-ONLY-password-43!", url: `${origin}/login` },
        { id: "4cbf7468-927d-457d-a842-1828a7fe0089", name: "Origem não correspondente", username: "ana.synthetic@other.invalid", password: "SYNTHETIC-ONLY-password-44!", url: "https://other.invalid/login" }
    ];
    const header = {
        formatVersion: fixture.header.formatVersion,
        schemaVersion: fixture.header.schemaVersion,
        vaultId: base64Url(decodeHex(fixture.header.vaultId)),
        kdfAlgorithm: fixture.header.kdfAlgorithm,
        kdfMemoryKiB: fixture.header.kdfParameters.memoryKiB,
        kdfIterations: fixture.header.kdfParameters.iterations,
        kdfParallelism: fixture.header.kdfParameters.parallelism,
        salt: base64Url(decodeHex(fixture.header.salt)),
        vaultKeyId: base64Url(decodeHex(fixture.header.vaultKeyId)),
        wrappedVaultKey: base64Url(decodeHex(fixture.header.wrappedVaultKey))
    };
    assert.equal(Buffer.from(header.vaultId, "base64url").toString("hex"), vaultId.replaceAll("-", ""));
    const key = await crypto.subtle.importKey("raw", decodeHex(fixture.expectedVek), { name: "AES-GCM" }, false, ["encrypt"]);
    const entries = [];
    for (const record of records) {
        const recordId = Uint8Array.from(record.id.replaceAll("-", "").match(/../g), value => Number.parseInt(value, 16));
        const envelope = await encryptVaultEntryWithCryptoKey(key, {
            vaultId: decodeHex(fixture.header.vaultId), vaultKeyId: decodeHex(fixture.header.vaultKeyId)
        }, recordId, {
            id: record.id, name: record.name, username: record.username, password: record.password,
            url: record.url, notes: "", category: "Testes", tags: [], isFavorite: false
        });
        recordId.fill(0);
        entries.push({ entryId: record.id, envelope: base64Url(envelope), revision: "1", syntheticPassword: record.password });
    }
    return { fixture, vaultId, header, entries };
}

function makeFakeWebHandler(vault, onRequest = () => {}, { serverOrigin, pageOrigin, behavior }) {
    const authorizationCodes = new Map();
    const tokenScopes = new Map();
    const idempotency = new Map();
    return async (request, response, origin) => {
        const extensionOrigin = request.headers.origin;
        if (extensionOrigin?.startsWith("chrome-extension://")) {
            response.setHeader("Access-Control-Allow-Origin", extensionOrigin);
            response.setHeader("Vary", "Origin");
            response.setHeader("Access-Control-Allow-Methods", "GET, POST, PUT, OPTIONS");
            response.setHeader("Access-Control-Allow-Headers", "Authorization, Content-Type, Accept, Idempotency-Key");
        }
        if (request.method === "OPTIONS") { response.writeHead(204); response.end(); return; }
        const url = new URL(request.url, serverOrigin ?? origin);
        onRequest(`${request.method} ${url.pathname}`);
        if (request.method === "GET" && url.pathname === "/login") {
            response.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" });
            response.end('<!doctype html><meta charset="utf-8"><title>Formulário sintético</title><form id="login"><label>Username <input name="username" type="email" autocomplete="username"></label><label>Password <input name="password" type="password" autocomplete="current-password"></label><button type="submit">Entrar</button></form><script>document.querySelector("#login").addEventListener("submit",event=>{event.preventDefault();event.currentTarget.dataset.submitted="true"})</script>');
            return;
        }
        if (request.method === "GET" && /^\/save-(?:duplicate|cancel|failure|retry)$/.test(url.pathname)) {
            response.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" });
            response.end(`<!doctype html><meta charset="utf-8"><title>Formulário sintético</title><form id="login"><label>Username <input name="username" type="email" autocomplete="username"></label><label>Password <input name="password" type="password" autocomplete="current-password"></label><button type="submit">Entrar</button></form><script>document.querySelector("#login").addEventListener("submit",event=>{event.preventDefault();event.currentTarget.remove()})</script>`);
            return;
        }
        if (request.method === "GET" && /^\/inline-(?:login|csp)$/.test(url.pathname)) {
            // /inline-csp prova que uma CSP estrita da página não impede o ícone nem o menu da extensão.
            const headers = { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" };
            if (url.pathname === "/inline-csp") headers["Content-Security-Policy"] = "default-src 'none'; style-src 'none'; img-src 'none'; frame-src 'none'; script-src 'none'";
            response.writeHead(200, headers);
            response.end('<!doctype html><meta charset="utf-8"><title>Login sintético</title><body style="margin:24px"><form id="login"><p><input name="username" type="email" autocomplete="username" style="width:280px"></p><p><input name="password" type="password" autocomplete="current-password" style="width:280px"></p></form>');
            return;
        }
        // Páginas sintéticas do ADR-0109: duas etapas (SPA que troca o campo), campos soltos criados tarde, shadow DOM aberto e iframe do mesmo site.
        if (request.method === "GET" && /^\/inline-(?:twostep|spa|shadow|iframe)$/.test(url.pathname)) {
            response.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" });
            const bodies = {
                "/inline-twostep": '<div id="app"><p><input name="identifier" type="email" autocomplete="username" style="width:280px"></p></div><script>window.__events=[];document.addEventListener("change",event=>{window.__events.push(event.target.name);if(event.target.name==="identifier")setTimeout(()=>{document.querySelector("#app").innerHTML=\'<p><input name="password" type="password" autocomplete="current-password" style="width:280px"></p>\'},400)})</script>',
                "/inline-spa": '<div id="root"></div><script>setTimeout(()=>{document.querySelector("#root").innerHTML=\'<p><input name="user" type="text" autocomplete="username" style="width:280px"></p><p><input name="pw" type="password" autocomplete="current-password" style="width:280px"></p>\'},700)</script>',
                "/inline-shadow": '<login-box></login-box><script>customElements.define("login-box",class extends HTMLElement{connectedCallback(){this.attachShadow({mode:"open"}).innerHTML=\'<form><p><input name="username" type="email" autocomplete="username" style="width:280px"></p><p><input name="password" type="password" autocomplete="current-password" style="width:280px"></p></form>\'}})</script>',
                "/inline-iframe": '<iframe id="inner" srcdoc=\'<form><p><input name="username" type="email" autocomplete="username" style="width:280px"></p><p><input name="password" type="password" autocomplete="current-password" style="width:280px"></p></form>\' style="width:420px;height:160px;border:0"></iframe>'
            };
            response.end(`<!doctype html><meta charset="utf-8"><title>Página sintética</title><body style="margin:24px">${bodies[url.pathname]}`);
            return;
        }
        if (request.method === "GET" && url.pathname === "/inline-register") {
            response.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" });
            response.end('<!doctype html><meta charset="utf-8"><title>Registo sintético</title><body style="margin:24px"><form id="signup"><p><input name="email" type="email" autocomplete="email" style="width:280px"></p><p><input name="pw" type="password" autocomplete="new-password" style="width:280px"></p><p><input name="pw2" type="password" autocomplete="new-password" style="width:280px"></p></form>');
            return;
        }
        if (request.method === "GET" && url.pathname === "/dynamic") {
            response.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" });
            response.end('<!doctype html><meta charset="utf-8"><title>Formulário dinâmico sintético</title><button id="create-form" type="button" onclick="setTimeout(()=>{const form=document.createElement(\'form\');form.id=\'login\';form.innerHTML=\'<input name=username autocomplete=username><input name=password type=password autocomplete=current-password><button type=submit>Entrar</button>\';form.addEventListener(\'submit\',event=>{event.preventDefault();form.dataset.submitted=\'true\'});document.body.append(form)},500)">Criar formulário</button>');
            return;
        }
        if (request.method === "GET" && url.pathname === "/connect/authorize") {
            const redirectUri = url.searchParams.get("redirect_uri");
            const state = url.searchParams.get("state");
            const challenge = url.searchParams.get("code_challenge");
            const scope = url.searchParams.get("scope");
            if (!redirectUri || !/^https:\/\/[a-p]{32}\.chromiumapp\.org\/$/.test(redirectUri) || !state || !challenge || url.searchParams.get("code_challenge_method") !== "S256"
                || !["vault.read", ENTRY_WRITE_SCOPE].includes(scope)) {
                response.writeHead(400); response.end(); return;
            }
            const code = crypto.randomUUID();
            authorizationCodes.set(code, { redirectUri, state, challenge, scope });
            response.writeHead(302, { Location: `${redirectUri}?code=${encodeURIComponent(code)}&state=${encodeURIComponent(state)}` });
            response.end();
            return;
        }
        if (request.method === "POST" && url.pathname === "/connect/token") {
            let body = "";
            for await (const chunk of request) { body += chunk; if (body.length > 8192) break; }
            const form = new URLSearchParams(body);
            const code = form.get("code");
            const record = authorizationCodes.get(code);
            const challenge = base64Url(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(form.get("code_verifier") ?? ""))));
            if (!record || record.redirectUri !== form.get("redirect_uri") || record.challenge !== challenge || form.get("grant_type") !== "authorization_code") { json(response, {}, 400); return; }
            authorizationCodes.delete(code);
            const accessToken = record.scope === ENTRY_WRITE_SCOPE ? "synthetic-browser-write-test-token" : "synthetic-browser-test-token";
            tokenScopes.set(accessToken, record.scope);
            json(response, { access_token: accessToken, token_type: "Bearer", expires_in: record.scope === ENTRY_WRITE_SCOPE ? 300 : 900, scope: record.scope });
            return;
        }
        if (request.method === "POST" && url.pathname === "/connect/revoke") { response.writeHead(204); response.end(); return; }
        const token = request.headers.authorization?.startsWith("Bearer ") ? request.headers.authorization.slice(7) : "";
        const scope = tokenScopes.get(token);
        if (request.method === "GET" && scope && scope.split(" ").includes("vault.read")) {
            if (url.pathname === "/api/account/vaults") { json(response, { vaults: [{ vaultId: vault.vaultId }] }); return; }
            if (url.pathname === `/api/vaults/${vault.vaultId}/header`) { json(response, vault.header); return; }
            if (url.pathname === `/api/vaults/${vault.vaultId}/entries`) {
                if (behavior?.failNextEntryLookup) { behavior.failNextEntryLookup = false; json(response, {}, 503); return; }
                const cursor = url.searchParams.get("after");
                const cursorIndex = cursor === null ? -1 : vault.entries.findIndex(entry => entry.entryId === cursor);
                if (cursor !== null && cursorIndex < 0) { json(response, {}, 400); return; }
                const index = cursorIndex + 1;
                const record = vault.entries[index];
                const barrier = activeEntryResponseBarrier;
                if (barrier) {
                    activeEntryResponseBarrier = null;
                    barrier.signalReached();
                    await barrier.responseReleased;
                }
                syntheticEntryPageCount++;
                if (!record && cursor !== null) syntheticTerminalPageCount++;
                json(response, {
                    entries: record ? [{ recordId: record.entryId, envelope: record.envelope, revision: record.revision ?? "1" }] : [],
                    nextAfter: record ? record.entryId : null
                });
                return;
            }
        }
        const entryCollection = `/api/vaults/${vault.vaultId}/records/entries`;
        const createEntry = request.method === "POST" && url.pathname === entryCollection;
        const updateMatch = request.method === "PUT" ? url.pathname.match(new RegExp(`^${entryCollection}/([0-9a-f-]{36})$`)) : null;
        if (createEntry || updateMatch) {
            if (!scope || !scope.split(" ").includes("vault.entries.write")) { json(response, {}, 403); return; }
            let raw = "";
            for await (const chunk of request) { raw += chunk; if (raw.length > 1_500_000) break; }
            let body;
            try { body = JSON.parse(raw); } catch { json(response, {}, 400); return; }
            const idempotencyKey = request.headers["idempotency-key"];
            if (typeof idempotencyKey !== "string" || !/^[0-9a-f-]{36}$/i.test(idempotencyKey)) { json(response, {}, 400); return; }
            const fingerprint = `${request.method}:${url.pathname}:${raw}`;
            const replay = idempotency.get(idempotencyKey);
            if (replay) {
                if (replay.fingerprint !== fingerprint) { json(response, {}, 409); return; }
                json(response, replay.body, replay.status);
                return;
            }
            const write = createEntry
                ? typeof body?.recordId === "string" && /^[0-9a-f-]{36}$/i.test(body.recordId) && body.revision === "1"
                : body?.expectedRevision === "1" && body?.revision === "2";
            if (!write || typeof body?.envelope !== "string" || body.envelope.length < 1 || !/^[A-Za-z0-9_-]+$/.test(body.envelope)) { json(response, {}, 400); return; }
            if (behavior?.failNextEntryWrite) { behavior.failNextEntryWrite = false; json(response, {}, 500); return; }
            if (createEntry) {
                if (vault.entries.some(entry => entry.entryId.toLowerCase() === body.recordId.toLowerCase())) { json(response, {}, 409); return; }
                vault.entries.push({ entryId: body.recordId, envelope: body.envelope, revision: body.revision });
                if (behavior) { behavior.entryWriteCount = (behavior.entryWriteCount ?? 0) + 1; behavior.entryCount = vault.entries.length; behavior.lastSavedRecordId = body.recordId; }
                const result = { recordId: body.recordId, revision: body.revision };
                idempotency.set(idempotencyKey, { fingerprint, status: 201, body: result });
                json(response, result, 201);
                return;
            }
            const existing = vault.entries.find(entry => entry.entryId.toLowerCase() === updateMatch[1].toLowerCase());
            if (!existing || existing.revision !== body.expectedRevision) { json(response, {}, 409); return; }
            existing.envelope = body.envelope;
            existing.revision = body.revision;
            if (behavior) { behavior.entryWriteCount = (behavior.entryWriteCount ?? 0) + 1; behavior.lastUpdatedRecordId = existing.entryId; }
            const result = { recordId: existing.entryId, revision: existing.revision };
            idempotency.set(idempotencyKey, { fingerprint, status: 200, body: result });
            json(response, result, 200);
            return;
        }
        json(response, {}, 404);
    };
}

async function waitFor(operation, description, timeoutMs = 20_000) {
    const deadline = Date.now() + timeoutMs;
    let lastError;
    while (Date.now() < deadline) {
        try { const result = await operation(); if (result) return result; }
        catch (error) { lastError = error; }
        await delay(200);
    }
    throw new Error(`Timed out while waiting for ${description}${lastError ? `: ${lastError.message}` : ""}`);
}

class CdpConnection {
    constructor(socket) {
        this.socket = socket;
        this.sequence = 0;
        this.pending = new Map();
        this.listeners = new Map();
        socket.addEventListener("message", event => {
            const message = JSON.parse(event.data);
            if (message.method) {
                for (const listener of this.listeners.get(message.method) ?? []) listener(message.params, message.sessionId);
                return;
            }
            const pending = this.pending.get(message.id);
            if (!pending) return;
            this.pending.delete(message.id);
            if (message.error) pending.reject(new Error(message.error.message)); else pending.resolve(message.result);
        });
    }
    static async connect(url) {
        const socket = new WebSocket(url);
        await new Promise((resolve, reject) => { socket.addEventListener("open", resolve, { once: true }); socket.addEventListener("error", reject, { once: true }); });
        return new CdpConnection(socket);
    }
    send(method, params = {}, sessionId) {
        const id = ++this.sequence;
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => { this.pending.delete(id); reject(new Error(`CDP timeout: ${method}`)); }, 30_000);
            this.pending.set(id, { resolve: result => { clearTimeout(timer); resolve(result); }, reject: error => { clearTimeout(timer); reject(error); } });
            this.socket.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
        });
    }
    close() { try { this.socket.close(); } catch {} }
    on(method, listener) {
        const listeners = this.listeners.get(method) ?? new Set();
        listeners.add(listener);
        this.listeners.set(method, listeners);
        return () => listeners.delete(listener);
    }
}

class CdpPipeConnection {
    constructor(readable, writable) {
        this.readable = readable;
        this.writable = writable;
        this.sequence = 0;
        this.pending = new Map();
        this.listeners = new Map();
        this.buffer = "";
        readable.setEncoding("utf8");
        readable.on("data", chunk => {
            this.buffer += chunk;
            let separator;
            while ((separator = this.buffer.indexOf("\0")) >= 0) {
                const message = JSON.parse(this.buffer.slice(0, separator));
                this.buffer = this.buffer.slice(separator + 1);
                if (message.method) {
                    for (const listener of this.listeners.get(message.method) ?? []) listener(message.params, message.sessionId);
                    continue;
                }
                const pending = this.pending.get(message.id);
                if (!pending) continue;
                this.pending.delete(message.id);
                if (message.error) pending.reject(new Error(message.error.message)); else pending.resolve(message.result);
            }
        });
    }
    send(method, params = {}, sessionId) {
        const id = ++this.sequence;
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => { this.pending.delete(id); reject(new Error(`CDP timeout: ${method}`)); }, 30_000);
            this.pending.set(id, { resolve: result => { clearTimeout(timer); resolve(result); }, reject: error => { clearTimeout(timer); reject(error); } });
            this.writable.write(`${JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) })}\0`);
        });
    }
    close() { this.readable.destroy(); this.writable.destroy(); }
    on(method, listener) {
        const listeners = this.listeners.get(method) ?? new Set();
        listeners.add(listener);
        this.listeners.set(method, listeners);
        return () => listeners.delete(listener);
    }
}

async function evaluate(cdp, sessionId, expression, { userGesture = false } = {}) {
    const result = await cdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, userGesture }, sessionId);
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description ?? result.exceptionDetails.text ?? "Page evaluation failed");
    return result.result?.value;
}

async function clickElement(cdp, sessionId, selector, targetId) {
    if (targetId) await cdp.send("Target.activateTarget", { targetId });
    await evaluate(cdp, sessionId, `document.querySelector(${JSON.stringify(selector)})?.scrollIntoView({ block: "center", inline: "center", behavior: "instant" })`);
    const { root } = await cdp.send("DOM.getDocument", {}, sessionId);
    const { nodeId } = await cdp.send("DOM.querySelector", { nodeId: root.nodeId, selector }, sessionId);
    if (!nodeId) throw new Error(`Browser UI element not found: ${selector}`);
    let model;
    try { ({ model } = await cdp.send("DOM.getBoxModel", { nodeId }, sessionId)); }
    catch (error) {
        let state = "unavailable";
        try { state = await evaluate(cdp, sessionId, `(()=>{const element=document.querySelector(${JSON.stringify(selector)});return element?{chain:(()=>{const result=[];for(let node=element;node;node=node.parentElement){const rect=node.getBoundingClientRect(),style=getComputedStyle(node);result.push({tag:node.tagName,id:node.id,hidden:node.hidden,display:style.display,visibility:style.visibility,rect:{x:rect.x,y:rect.y,width:rect.width,height:rect.height}})}return result})()}:null})()`); } catch {}
        throw new Error(`Could not compute box model for ${selector}: ${error.message}; element=${JSON.stringify(state)}`);
    }
    const quad = model.content;
    const x = (quad[0] + quad[2] + quad[4] + quad[6]) / 4;
    const y = (quad[1] + quad[3] + quad[5] + quad[7]) / 4;
    for (const params of [
        { type: "mouseMoved", x, y },
        { type: "mousePressed", x, y, button: "left", clickCount: 1 },
        { type: "mouseReleased", x, y, button: "left", clickCount: 1 }
    ]) {
        try { await cdp.send("Input.dispatchMouseEvent", params, sessionId); }
        catch (error) { throw new Error(`Browser click failed for ${selector} at ${params.type}: ${error.message}`); }
    }
}

async function typeText(cdp, sessionId, selector, value) {
    await evaluate(cdp, sessionId, `document.querySelector(${JSON.stringify(selector)})?.focus()`);
    await cdp.send("Input.insertText", { text: value }, sessionId);
    await waitFor(async () => await evaluate(cdp, sessionId, `document.querySelector(${JSON.stringify(selector)})?.value === ${JSON.stringify(value)}`), "trusted synthetic input text");
}

async function clickEmbeddedElement(cdp, pageSession, frameSession, selector, frameTitle = popupLabel("barDocTitle")) {
    const frame = await evaluate(cdp, pageSession, `(()=>{const element=document.querySelector('iframe[title="${frameTitle}"]');if(!element) return null;const r=element.getBoundingClientRect();return {x:r.left,y:r.top,width:r.width,height:r.height}})()`);
    const button = await evaluate(cdp, frameSession, `(()=>{const element=document.querySelector(${JSON.stringify(selector)});if(!element||element.hidden||element.disabled) return null;const r=element.getBoundingClientRect();return {x:r.left,y:r.top,width:r.width,height:r.height}})()`);
    if (!frame || !button) throw new Error(`Embedded save-prompt control unavailable: ${selector}`);
    const x = Math.round(frame.x + button.x + button.width / 2);
    const y = Math.round(frame.y + button.y + button.height / 2);
    await cdp.send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y }, pageSession);
    // The real IntersectionObserver v2 callback can start or reset the window after the prompt is rendered/resized.
    await delay(2_000);
    await cdp.send("Input.dispatchMouseEvent", { type: "mousePressed", x, y, button: "left", clickCount: 1 }, pageSession);
    await cdp.send("Input.dispatchMouseEvent", { type: "mouseReleased", x, y, button: "left", clickCount: 1 }, pageSession);
}

async function attach(cdp, targetId) {
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
    await cdp.send("Runtime.enable", {}, sessionId);
    await cdp.send("Page.enable", {}, sessionId);
    return sessionId;
}

async function attachWorker(cdp, targetId) {
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
    await cdp.send("Runtime.enable", {}, sessionId);
    return sessionId;
}

async function installUnpackedExtension(cdp, extensionPath) {
    const result = await cdp.send("Extensions.loadUnpacked", { path: extensionPath });
    if (!/^[a-p]{32}$/.test(result?.id ?? "")) throw new Error("Browser did not return a valid unpacked extension ID.");
    return result.id;
}

async function executeBrowser(browserName, executable, installMode, origin, extensionPath, screenshotsRoot, fixture) {
    const fixturePassword = fixture.password;
    const scenarioResults = [];
    syntheticEntryPageCount = 0;
    syntheticTerminalPageCount = 0;
    const profileRoot = await mkdtemp(path.join(tmpdir(), `PocketVault-${browserName}-test-`));
    const launchArgs = [
        `--user-data-dir=${path.join(profileRoot, "profile")}`,
        "--remote-debugging-pipe", "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-background-networking",
        "--disable-component-update", "--ignore-certificate-errors"
    ];
    launchArgs.push("--host-resolver-rules=MAP localhost.evil.test 127.0.0.1,MAP form.synthetic.test 127.0.0.1");
    launchArgs.push(colorScheme === "dark" ? "--force-dark-mode" : "--force-light-mode");
    launchArgs.push(`--lang=${uiLanguage}`);
    if (installMode === "cdp") launchArgs.push("--enable-unsafe-extension-debugging");
    launchArgs.push("about:blank");
    const child = spawn(executable, launchArgs, { windowsHide: false, stdio: ["ignore", "ignore", "pipe", "pipe", "pipe"] });
    let browserLogs = "";
    child.stderr.setEncoding("utf8");
    child.stderr.on("data", value => { browserLogs = `${browserLogs}${value}`.slice(-20_000); });
    let browser;
    try {
        browser = new CdpPipeConnection(child.stdio[4], child.stdio[3]);
        const browserVersion = await waitFor(async () => await browser.send("Browser.getVersion").then(result => result.product ? result : false), `${browserName} DevTools startup`, 25_000);
        const targets = () => browser.send("Target.getTargets").then(result => result.targetInfos);
        const extensionId = await installUnpackedExtension(browser, extensionPath);
        assert.match(extensionId, /^[a-p]{32}$/);
        const extensionOrigin = `chrome-extension://${extensionId}`;
        const pageTarget = await waitFor(async () => (await targets()).find(target => target.type === "page" && target.url === "about:blank"), `${browserName} initial browser tab`);
        const pageSession = await attach(browser, pageTarget.targetId);
        await browser.send("Page.navigate", { url: `${origin}/login` }, pageSession);
        await waitFor(async () => await evaluate(browser, pageSession, "location.pathname === '/login'"), `${browserName} synthetic HTTPS login page`);
        await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
        let currentPageUrl = `${origin}/login`;
        const browserTab = (await browser.send("Target.getTargets", { filter: [{ type: "tab" }] })).targetInfos.find(target => target.url === currentPageUrl);
        if (!browserTab) throw new Error(`The browser did not expose the active web contents as a tab target: ${JSON.stringify((await browser.send("Target.getTargets", { filter: [{ type: "tab" }] })).targetInfos)}`);
        const popupUrl = `${extensionOrigin}/popup/index.html`;
        // Em Chrome 159 o popup da barra de ferramentas pode fechar-se entre abrir e anexar (a sessão CDP desaparece
        // com o alvo). Não é defeito da extensão: reabre-se o popup, no máximo três vezes, antes de falhar.
        const openPopup = async (attempt = 1) => {
            try { return await openPopupOnce(); }
            catch (error) {
                if (attempt >= 3 || !/Session with given id not found|Target closed|No target with given id|visible action popup/i.test(String(error?.message))) throw error;
                await delay(300);
                return openPopup(attempt + 1);
            }
        };
        const openPopupOnce = async () => {
            const existing = (await targets()).filter(candidate => candidate.type === "page" && candidate.url === popupUrl);
            for (const target of existing) await browser.send("Target.closeTarget", { targetId: target.targetId });
            if (existing.length) await waitFor(async () => !(await targets()).some(candidate => candidate.type === "page" && candidate.url === popupUrl), `${browserName} stale action popup closed`, 5_000);
            const currentTab = (await browser.send("Target.getTargets", { filter: [{ type: "tab" }] })).targetInfos.find(target => target.url === currentPageUrl);
            if (!currentTab) throw new Error(`${browserName} synthetic HTTPS tab was not available to open the extension popup.`);
            await browser.send("Extensions.triggerAction", { id: extensionId, targetId: currentTab.targetId });
            const popup = await waitFor(async () => (await targets()).find(candidate => candidate.type === "page" && candidate.url === popupUrl), `${browserName} PocketVault action popup`);
            await browser.send("Target.activateTarget", { targetId: popup.targetId });
            const sessionId = await attach(browser, popup.targetId);
            await waitFor(async () => await evaluate(browser, sessionId, "document.visibilityState === 'visible' && document.hasFocus()"), `${browserName} visible action popup`, 5_000);
            return { targetId: popup.targetId, sessionId };
        };
        let popup = await openPopup();
        let popupTargetId = popup.targetId;
        let popupSession = popup.sessionId;
        const ensurePopup = async () => {
            let target = (await targets()).find(candidate => candidate.type === "page" && candidate.url === popupUrl);
            if (!target) {
                popup = await openPopup();
                popupTargetId = popup.targetId;
                popupSession = popup.sessionId;
                return;
            }
            if (target.targetId !== popupTargetId) {
                popupTargetId = target.targetId;
                popupSession = await attach(browser, target.targetId);
                return;
            }
            try { await evaluate(browser, popupSession, "document.readyState"); }
            catch { popupSession = await attach(browser, target.targetId); }
        };

        await waitFor(async () => {
            const state = await evaluate(browser, popupSession, "({ready:document.readyState,href:location.href,login:!!document.querySelector('#login'),title:document.title,body:document.body?.innerText})");
            if (state?.login) return true;
            throw new Error(`Popup state: ${JSON.stringify(state)}; targets: ${JSON.stringify((await targets()).map(({type,url,title})=>({type,url,title})))}`);
        }, `${browserName} extension popup`);
        await waitFor(async () => await evaluate(browser, popupSession, "globalThis.__pocketVaultE2EPopupReady === true"), `${browserName} popup event handlers`);
        if (screenshotsOnly) {
            await mkdir(screenshotsRoot, { recursive: true });
            const visualState = await evaluate(browser, popupSession, "(()=>{const ids=['signed-out-state','authenticated-state','view-credentials','vault-locked-view'];return {bodyText:document.body.innerText,viewport:{width:innerWidth,height:innerHeight},elements:Object.fromEntries(ids.map(id=>{const element=document.getElementById(id),rect=element.getBoundingClientRect();return [id,{hidden:element.hidden,display:getComputedStyle(element).display,rect:{x:rect.x,y:rect.y,width:rect.width,height:rect.height}}]}))}})()");
            const browserVersion = await browser.send("Browser.getVersion");
            for (const scheme of ["light", "dark"]) {
                await browser.send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: scheme }] }, popupSession);
                await delay(100);
                const screenshot = await browser.send("Page.captureScreenshot", { format: "png", captureBeyondViewport: true }, popupSession);
                await writeFile(path.join(screenshotsRoot, `autofill-${browserName}-popup-${scheme}.png`), Buffer.from(screenshot.data, "base64"), { flag: "wx" });
            }
            // A janela da toolbar abre estreita sob automação (largura medida acima). Para prints legíveis abre-se a mesma página
            // do popup num separador com o tamanho real (380x600); é o mesmo documento, não a janela da toolbar.
            const shotTarget = await browser.send("Target.createTarget", { url: popupUrl });
            const shotSession = await attach(browser, shotTarget.targetId);
            await browser.send("Emulation.setDeviceMetricsOverride", { width: 380, height: 600, deviceScaleFactor: 2, mobile: false }, shotSession);
            await waitFor(async () => await evaluate(browser, shotSession, "!!document.querySelector('#login') && !document.querySelector('[data-i18n]')?.textContent === false"), `${browserName} popup page for screenshots`);
            for (const view of ["credentials", "generator", "settings"]) {
                await evaluate(browser, shotSession, `document.querySelector('#nav-${view}').click()`);
                for (const scheme of ["light", "dark"]) {
                    await browser.send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: scheme }] }, shotSession);
                    await delay(150);
                    const shot = await browser.send("Page.captureScreenshot", { format: "png" }, shotSession);
                    await writeFile(path.join(screenshotsRoot, `${browserName}-${uiLanguage}-${view}-${scheme}.png`), Buffer.from(shot.data, "base64"), { flag: "wx" });
                }
            }
            console.log(`${browserName}: lang=${await evaluate(browser, shotSession, "document.documentElement.lang")}; heading=${await evaluate(browser, shotSession, "document.querySelector('#signed-out-state h2').textContent")}`);
            await writeFile(path.join(screenshotsRoot, `${browserName}-popup-metadata.json`), `${JSON.stringify({ browser: browserVersion.product, userAgent: browserVersion.userAgent, popupTargetId, state: "signed-out", viewport: visualState.viewport, geometry: visualState.elements }, null, 2)}\n`, { flag: "wx" });
            console.log(`${browserName}: signed-out light/dark screenshots captured from toolbar popup target ${popupTargetId}; browser=${browserVersion.product}; viewport=${JSON.stringify(visualState.viewport)}.`);
            return { browser: browserVersion.product, viewport: visualState.viewport };
        }
        let worker;
        try {
            worker = await waitFor(async () => (await targets()).find(target => target.type === "service_worker" && target.url.startsWith(`${extensionOrigin}/`)), `${browserName} PocketVault extension worker`);
        } catch (error) {
            const state = await evaluate(browser, popupSession, "({manifest:chrome.runtime.getManifest(),registrations:navigator.serviceWorker.getRegistrations().then(items=>items.map(item=>item.active?.scriptURL))})");
            let extensionsStatus = "unavailable";
            try {
                const diagnosticTarget = await browser.send("Target.createTarget", { url: "chrome://extensions-internals/" });
                const diagnosticSession = await attach(browser, diagnosticTarget.targetId);
                extensionsStatus = await evaluate(browser, diagnosticSession, "document.body?.innerText ?? ''");
                await browser.send("Target.closeTarget", { targetId: diagnosticTarget.targetId });
            } catch {}
            let ownExtensionStatus = "unavailable";
            try { ownExtensionStatus = JSON.parse(extensionsStatus).find(item => item.id === extensionId) ?? "not found"; } catch {}
            throw new Error(`${error.message}; manifest=${JSON.stringify(state?.manifest)}; ownExtensionStatus=${JSON.stringify(ownExtensionStatus)}; targets=${JSON.stringify((await targets()).map(({type,url})=>({type,url})))}; logs=${browserLogs}`);
        }
        const workerSession = await attachWorker(browser, worker.targetId);
        const installedManifest = await evaluate(browser, workerSession, "JSON.stringify(chrome.runtime.getManifest())");
        try { await waitFor(async () => await evaluate(browser, popupSession, "(async()=>!!(await chrome.storage.session.get(['pendingAuthPkce'])).pendingAuthPkce)()"), `${browserName} synthetic PKCE preparation`); }
        catch (error) {
            const state = await evaluate(browser, popupSession, `(async()=>({permission:await chrome.permissions.contains({origins:[${JSON.stringify(`${origin}/*`)}]}),all:await chrome.permissions.getAll(),probe:await chrome.runtime.sendMessage({protocolVersion:1,requestId:'e2e_auth_probe_01',type:'AUTH_START'})}))()`);
            throw new Error(`${error.message}; authProbe=${JSON.stringify(state)}`);
        }
        // The worker persists the PKCE record immediately before resolving AUTH_START;
        // give that response time to reach the popup's preparedAuthorization closure.
        await delay(2_000);
        await evaluate(browser, popupSession, "document.querySelector('#login').addEventListener('click',()=>globalThis.__pocketVaultE2ELoginClicked=true,{once:true,capture:true})");
        await clickElement(browser, popupSession, "#login", popupTargetId);
        try { await waitFor(async () => (await evaluate(browser, popupSession, "document.querySelector('#account-status').textContent")) === popupLabel("accountAuthenticated"), `${browserName} synthetic Web sign-in`, 30_000); }
        catch (error) { const state = await evaluate(browser, popupSession, "(async()=>({account:document.querySelector('#account-status').textContent,message:document.querySelector('#message').textContent,buttonDisabled:document.querySelector('#login').disabled,loginClicked:globalThis.__pocketVaultE2ELoginClicked===true,sessionMetadata:await chrome.storage.session.get(null).then(value=>({keys:Object.keys(value).sort(),accessTokenType:typeof value.accessToken,accessTokenLength:typeof value.accessToken===\"string\"?value.accessToken.length:null,expiresAtFuture:Number.isSafeInteger(value.expiresAt)&&value.expiresAt>Date.now()}))}))()"); throw new Error(`${error.message}; popup=${JSON.stringify(state)}; apiRequests=${JSON.stringify(fakeApiRequests)}; targets=${JSON.stringify((await targets()).map(({type,url})=>({type,url})))}; logs=${browserLogs}`); }
        await ensurePopup();
        await waitFor(async () => await evaluate(browser, popupSession, "globalThis.__pocketVaultE2EPopupReady === true"), `${browserName} authenticated popup event handlers`);
        await waitFor(async () => (await evaluate(browser, popupSession, "document.querySelector('#vault-list').options.length")) === 1, `${browserName} synthetic vault listing`);
        await evaluate(browser, popupSession, "document.querySelector('#prepare').addEventListener('click',()=>globalThis.__pocketVaultE2EPrepareClicked=true,{once:true,capture:true})");
        // Com um só cofre a preparação é automática (o botão fica escondido); o campo só fica ativo quando está preparado.
        await evaluate(browser, popupSession, "(()=>{const button=document.querySelector('#prepare');if(!button.hidden)button.click();})()", { userGesture: true });
        try { await waitFor(async () => (await evaluate(browser, popupSession, "!document.querySelector('#unlock-form').hidden&&!document.querySelector('#master-password').disabled")), `${browserName} vault preparation`); }
        catch (error) { const state = await evaluate(browser, popupSession, "(async()=>({message:document.querySelector('#message').textContent,prepareDisabled:document.querySelector('#prepare').disabled,prepareClicked:globalThis.__pocketVaultE2EPrepareClicked===true,unlockHidden:document.querySelector('#unlock-form').hidden,account:document.querySelector('#account-status').textContent,vault:document.querySelector('#vault-status').textContent,mode:document.querySelector('#vault-mode')?.value,selectedVault:document.querySelector('#vault-list').value,vaultOptions:document.querySelector('#vault-list').options.length,workerStatus:await chrome.runtime.sendMessage({protocolVersion:1,requestId:'e2e_status_02',type:'GET_STATUS'}),workerVault:await chrome.runtime.sendMessage({protocolVersion:1,requestId:'e2e_status_03',type:'GET_VAULT_STATUS'})}))()"); throw new Error(`${error.message}; popup=${JSON.stringify(state)}; apiRequests=${JSON.stringify(fakeApiRequests)}`); }
        await evaluate(browser, popupSession, `document.querySelector('#master-password').value=${JSON.stringify(fixturePassword)}`);
        await clickElement(browser, popupSession, "#unlock", popupTargetId);
        await waitFor(async () => (await evaluate(browser, workerSession, "globalThis.__pocketVaultE2EUnlockStarted ?? null"))?.passwordPresent === true, `${browserName} unlock handoff reached worker`);
        const unlockPopupTargetId = popupTargetId;
        await browser.send("Target.closeTarget", { targetId: unlockPopupTargetId });
        const offscreenUrl = `${extensionOrigin}/offscreen/index.html`;
        let offscreenTargetId = null;
        let offscreenSession = null;
        const offscreenState = async () => {
            const target = (await targets()).find(candidate => candidate.type === "background_page" && candidate.url === offscreenUrl);
            if (!target) { offscreenTargetId = null; offscreenSession = null; return null; }
            try {
                if (target.targetId !== offscreenTargetId || !offscreenSession) {
                    offscreenTargetId = target.targetId;
                    offscreenSession = await attach(browser, target.targetId);
                }
                return await evaluate(browser, offscreenSession, "globalThis.__pocketVaultE2EState?.() ?? null");
            } catch {
                if (!(await targets()).some(candidate => candidate.targetId === target.targetId)) {
                    offscreenTargetId = null;
                    offscreenSession = null;
                    return null;
                }
                offscreenSession = await attach(browser, target.targetId);
                return evaluate(browser, offscreenSession, "globalThis.__pocketVaultE2EState?.() ?? null");
            }
        };
        try {
            await waitFor(async () => (await offscreenState())?.state === "UNLOCKED", `${browserName} offscreen unlock after popup closure`, 180_000);
        } catch (error) {
            throw new Error(`${error.message}; offscreenState=${JSON.stringify(await offscreenState())}; apiRequests=${JSON.stringify(fakeApiRequests)}; targets=${JSON.stringify((await targets()).map(({type,url})=>({type,url})))}; logs=${browserLogs}`);
        }
        popup = await openPopup();
        popupTargetId = popup.targetId;
        popupSession = popup.sessionId;
        try { await waitFor(async () => (await evaluate(browser, popupSession, "document.querySelector('#vault-status').textContent")) === popupLabel("vaultUnlocked"), `${browserName} popup restored unlocked state`); }
        catch (error) {
            let popupState = "unavailable";
            try { popupState = await evaluate(browser, popupSession, "(async()=>{const session=await chrome.storage.session.get(null);let tab=null;try{tab=await new Promise(resolve=>chrome.tabs.getCurrent(value=>resolve(value?{id:value.id,url:value.url,windowId:value.windowId}:null)))}catch{};const workerStatus=await chrome.runtime.sendMessage({protocolVersion:1,requestId:`e2e_status_${crypto.randomUUID()}`,type:'GET_STATUS'});return {account:document.querySelector('#account-status').textContent,vault:document.querySelector('#vault-status').textContent,message:document.querySelector('#message').textContent,credentials:document.querySelector('#credentials-status').textContent,sessionMetadata:{keys:Object.keys(session).sort(),accessToken:{type:typeof session.accessToken,length:typeof session.accessToken==='string'?session.accessToken.length:null},expiresAtFuture:Number.isSafeInteger(session.expiresAt)&&session.expiresAt>Date.now()},workerStatus,popupContext:{href:location.href,runtimeId:chrome.runtime.id,currentTab:tab}}})()"); } catch (diagnosticError) { popupState = `diagnostic failed: ${diagnosticError.message}`; }
            const targetInfo = (await targets()).find(target => target.targetId === popupTargetId);
            let senderDiagnostics = "unavailable";
            let routerDiagnostics = "unavailable";
            try {
                const currentWorker = (await targets()).find(target => target.type === "service_worker" && target.url.startsWith(`${extensionOrigin}/`));
                if (currentWorker) {
                    const currentWorkerSession = await attachWorker(browser, currentWorker.targetId);
                    senderDiagnostics = await evaluate(browser, currentWorkerSession, "globalThis.__pocketVaultE2ESenderDiagnostics ?? []");
                    routerDiagnostics = await evaluate(browser, currentWorkerSession, "globalThis.__pocketVaultE2ERouterDiagnostics ?? []");
                }
            } catch (diagnosticError) { senderDiagnostics = `worker probe unavailable: ${diagnosticError.message}`; }
            const offscreenStatus = await offscreenState();
            let offscreenDiagnostics = "unavailable";
            try { if (offscreenSession) offscreenDiagnostics = await evaluate(browser, offscreenSession, "globalThis.__pocketVaultE2EOffscreenDiagnostics ?? []"); } catch (diagnosticError) { offscreenDiagnostics = `offscreen probe unavailable: ${diagnosticError.message}`; }
            throw new Error(`${error.message}; diagnostic=${JSON.stringify({popupState,popupTarget:targetInfo ? {type:targetInfo.type,url:targetInfo.url,attached:targetInfo.attached,openerId:targetInfo.openerId} : null,senderDiagnostics,routerDiagnostics,offscreenState:offscreenStatus,offscreenDiagnostics,apiRequests:fakeApiRequests})}`);
        }

        await evaluate(browser, popupSession, "document.querySelector('#refresh-credentials').click()", { userGesture: true });
        try { await waitFor(async () => (await evaluate(browser, popupSession, "document.querySelector('#credentials-list').children.length")) === 2, `${browserName} two matching synthetic entries`, 30_000); }
        catch (error) {
            popup = await openPopup(); popupTargetId = popup.targetId; popupSession = popup.sessionId;
            const listDiagnostic = await evaluate(browser, popupSession, "(async()=>{const result=await chrome.runtime.sendMessage({protocolVersion:1,requestId:`e2e_list_${crypto.randomUUID()}`,type:'LIST_MATCHING_CREDENTIALS',vaultId:document.querySelector('#vault-list').value,allowSubdomains:false});return {credentialsStatus:document.querySelector('#credentials-status').textContent,account:document.querySelector('#account-status').textContent,vault:document.querySelector('#vault-status').textContent,workerResponse:{ok:result?.ok===true,state:typeof result?.state==='string'?result.state:null,error:typeof result?.error==='string'?result.error:null,entryCount:Array.isArray(result?.entries)?result.entries.length:null}}})()");
            let errorPopupCapture = { result: "BLOCKED" };
            try {
                await mkdir(screenshotsRoot, { recursive: true });
                const errorState = await evaluate(browser, popupSession, "(()=>({viewport:{width:innerWidth,height:innerHeight},account:document.querySelector('#account-status').textContent,vault:document.querySelector('#vault-status').textContent,credentials:document.querySelector('#credentials-status').textContent,entryCount:document.querySelector('#credentials-list').children.length}))()");
                for (const scheme of ["light", "dark"]) {
                    await browser.send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: scheme }] }, popupSession);
                    await delay(100);
                    const image = await browser.send("Page.captureScreenshot", { format: "png", captureBeyondViewport: true }, popupSession);
                    await writeFile(path.join(screenshotsRoot, `${browserName}-unlocked-list-error-${scheme}.png`), Buffer.from(image.data, "base64"), { flag: "wx" });
                }
                await writeFile(path.join(screenshotsRoot, `${browserName}-unlocked-list-error-metadata.json`), `${JSON.stringify({ browser: browserVersion.product, userAgent: browserVersion.userAgent, viewport: errorState.viewport, state: "signed in; vault unlocked; credential listing error", account: errorState.account, vault: errorState.vault, credentials: errorState.credentials, entryCount: errorState.entryCount }, null, 2)}\n`, { flag: "wx" });
                errorPopupCapture = { result: "PASS", browser: browserVersion.product, viewport: errorState.viewport, state: "signed in; vault unlocked; credential listing error" };
            } catch (captureError) { errorPopupCapture = { result: "FAIL", error: captureError.message.slice(0, 500) }; }
            await offscreenState();
            let offscreenDiagnostics = "unavailable";
            try { if (offscreenSession) offscreenDiagnostics = await evaluate(browser, offscreenSession, "globalThis.__pocketVaultE2EOffscreenDiagnostics ?? []"); } catch (diagnosticError) { offscreenDiagnostics = `offscreen probe unavailable: ${diagnosticError.message}`; }
            let findProbe = "unavailable";
            try { if (offscreenSession) findProbe = await evaluate(browser, offscreenSession, "(()=>{const value=globalThis.__pocketVaultE2EFindProbe;return value?{...value}:null})()"); } catch (diagnosticError) { findProbe = `handler probe unavailable: ${diagnosticError.message}`; }
            let workerResponses = "unavailable";
            try { workerResponses = await evaluate(browser, workerSession, "globalThis.__pocketVaultE2EWorkerResponses ?? []"); } catch (diagnosticError) { workerResponses = `worker probe unavailable: ${diagnosticError.message}`; }
            throw new Error(`${error.message}; errorPopupCapture=${JSON.stringify(errorPopupCapture)}; listDiagnostic=${JSON.stringify({syntheticPageCount:syntheticEntryPageCount,emptyTerminalPages:syntheticTerminalPageCount,listDiagnostic,findProbe,workerResponses,offscreenDiagnostics,apiRequests:fakeApiRequests,apiResponses:fakeApiResponses})}`);
        }
        const summary = await evaluate(browser, popupSession, "({status:document.querySelector('#credentials-status').textContent, text:document.querySelector('#credentials-list').innerText, passwordVisible:[...document.querySelectorAll('#credentials-list input')].length})");
        assert.match(summary.text, /Conta sintética de teste/);
        assert.match(summary.text, /ana\.synthetic@example\.test/);
        assert.match(summary.text, /ana\.synthetic\+backup@example\.test/);
        assert.equal((summary.text.match(new RegExp(popupLabel("fill"), "g")) ?? []).length, 2);
        assert.equal(summary.passwordVisible, 0);
        assert.doesNotMatch(summary.text, /SYNTHETIC-ONLY/);
        assert.ok(syntheticTerminalPageCount > 0, `${browserName} must fetch an empty terminal page after the last nonempty page`);

        // Pesquisa em todo o cofre: encontra por utilizador, nunca mostra password e a lista do site volta ao limpar.
        await evaluate(browser, popupSession, "(()=>{const input=document.querySelector('#search-input');input.value='backup';document.querySelector('#search-form').requestSubmit();})()", { userGesture: true });
        await waitFor(async () => (await evaluate(browser, popupSession, "document.querySelector('#search-results').children.length")) === 1, `${browserName} search finds one synthetic entry`, 30_000);
        const searchSummary = await evaluate(browser, popupSession, "({text:document.querySelector('#search-results').innerText,listHidden:document.querySelector('#credentials-list').hidden,hasPassword:!!document.querySelector('#search-results input[type=password]')})");
        assert.match(searchSummary.text, /ana\.synthetic\+backup@example\.test/);
        assert.doesNotMatch(searchSummary.text, /SYNTHETIC-ONLY/);
        assert.equal(searchSummary.listHidden, true);
        assert.equal(searchSummary.hasPassword, false);
        if (evidenceDirectory) {
            await mkdir(screenshotsRoot, { recursive: true });
            const searchShot = await browser.send("Page.captureScreenshot", { format: "png", captureBeyondViewport: true }, popupSession);
            await writeFile(path.join(screenshotsRoot, `${browserName}-search-results.png`), Buffer.from(searchShot.data, "base64"));
        }
        await evaluate(browser, popupSession, "document.querySelector('#search-clear').click()", { userGesture: true });
        assert.equal(await evaluate(browser, popupSession, "document.querySelector('#credentials-list').hidden"), false);
        assert.equal(await evaluate(browser, popupSession, "document.querySelector('#credentials-list').children.length"), 2);

        await mkdir(screenshotsRoot, { recursive: true });
        const matchedViewport = await evaluate(browser, popupSession, "({width:innerWidth,height:innerHeight})");
        for (const scheme of ["light", "dark"]) {
            await browser.send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: scheme }] }, popupSession);
            assert.equal(await evaluate(browser, popupSession, "matchMedia('(prefers-color-scheme: dark)').matches"), scheme === "dark");
            const screenshot = await browser.send("Page.captureScreenshot", { format: "png", captureBeyondViewport: true }, popupSession);
            await writeFile(path.join(screenshotsRoot, `autofill-${browserName}-matched-${scheme}.png`), Buffer.from(screenshot.data, "base64"), { flag: "wx" });
        }
        await writeFile(path.join(screenshotsRoot, `${browserName}-matched-metadata.json`), `${JSON.stringify({ browser: browserVersion.product, viewport: matchedViewport, state: "signed in; vault unlocked; two matching synthetic credentials", syntheticEntryCount: 3, emptyTerminalPagesRequested: syntheticTerminalPageCount, result: "PASS: list stage and terminal-page assertion" }, null, 2)}\n`, { flag: "wx" });

        await clickElement(browser, popupSession, "#credentials-list button", popupTargetId);
        await waitFor(async () => await evaluate(browser, pageSession, "document.querySelector('input[name=username]')?.value === 'ana.synthetic@example.test' && document.querySelector('input[name=password]')?.value === 'SYNTHETIC-ONLY-password-42!'"), `${browserName} real HTTPS form fill`, 30_000);
        const submitted = await evaluate(browser, pageSession, "document.querySelector('#login').dataset.submitted === 'true'");
        assert.equal(submitted, false);
        const remainingPopup = (await targets()).find(target => target.type === "page" && target.url === popupUrl);
        if (remainingPopup) await browser.send("Target.closeTarget", { targetId: remainingPopup.targetId });
        await waitFor(async () => !(await targets()).some(target => target.type === "page" && target.url === popupUrl), `${browserName} previous action popup closed`, 5_000);
        currentPageUrl = `${origin}/login?nav-flight=1`;
        await browser.send("Page.navigate", { url: currentPageUrl }, pageSession);
        await waitFor(async () => await evaluate(browser, pageSession, "location.search === '?nav-flight=1'"), `${browserName} fill-navigation source document`);
        await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
        popup = await openPopup(); popupTargetId = popup.targetId; popupSession = popup.sessionId;
        await waitFor(async () => await evaluate(browser, popupSession, "globalThis.__pocketVaultE2EPopupReady === true"), `${browserName} popup for delayed fill`);
        await waitFor(async () => (await evaluate(browser, popupSession, "document.querySelector('#credentials-list').children.length")) === 2, `${browserName} delayed-fill credential list`);
        const previousFillCount = await evaluate(browser, workerSession, "(globalThis.__pocketVaultE2EFillResponses ?? []).length");
        const fillBarrier = armEntryResponseBarrier();
        try {
            await clickElement(browser, popupSession, "#credentials-list li:nth-child(1) .button-primary", popupTargetId);
            await waitForSignal(fillBarrier.requestReached, `${browserName} delayed fill entry request`);
            currentPageUrl = `${origin}/login?nav-flight=2`;
            await browser.send("Page.navigate", { url: currentPageUrl }, pageSession);
            await waitFor(async () => await evaluate(browser, pageSession, "location.search === '?nav-flight=2' && document.querySelector('input[name=username]')?.value === '' && document.querySelector('input[name=password]')?.value === ''"), `${browserName} navigation to blank login document`);
        } finally { fillBarrier.release(); }
        await waitFor(async () => (await evaluate(browser, workerSession, `(globalThis.__pocketVaultE2EFillResponses ?? []).length > ${previousFillCount}`)), `${browserName} delayed fill operation completion`);
        const fillResponse = await evaluate(browser, workerSession, "(globalThis.__pocketVaultE2EFillResponses ?? []).at(-1) ?? null");
        assert.deepEqual(fillResponse, { ok: true, state: "STALE" });
        const destinationFields = await evaluate(browser, pageSession, "({username:document.querySelector('input[name=username]')?.value ?? null,password:document.querySelector('input[name=password]')?.value ?? null})");
        assert.deepEqual(destinationFields, { username: "", password: "" });
        scenarioResults.push({ scenario: "navigation during delayed fill", result: "PASS", workerState: fillResponse.state, destinationFieldsEmpty: true });
        currentPageUrl = `${origin}/dynamic`;
        await browser.send("Page.navigate", { url: currentPageUrl }, pageSession);
        await waitFor(async () => await evaluate(browser, pageSession, "location.pathname === '/dynamic'"), `${browserName} dynamic form page`);
        await evaluate(browser, pageSession, "document.querySelector('#create-form').click()", { userGesture: true });
        await waitFor(async () => await evaluate(browser, pageSession, "!!document.querySelector('#login input[name=username]') && !!document.querySelector('#login input[name=password]')"), `${browserName} dynamically inserted login form`);
        await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
        popup = await openPopup(); popupTargetId = popup.targetId; popupSession = popup.sessionId;
        await waitFor(async () => await evaluate(browser, popupSession, "globalThis.__pocketVaultE2EPopupReady === true"), `${browserName} popup after page navigation`);
        await evaluate(browser, popupSession, "document.querySelector('#refresh-credentials').click()", { userGesture: true });
        await waitFor(async () => { await ensurePopup(); return (await evaluate(browser, popupSession, "document.querySelector('#credentials-list').children.length")) === 2; }, `${browserName} dynamic-page matching list`);
        await clickElement(browser, popupSession, "#credentials-list li:nth-child(2) .button-primary", popupTargetId);
        await waitFor(async () => await evaluate(browser, pageSession, "document.querySelector('input[name=username]')?.value === 'ana.synthetic+backup@example.test' && document.querySelector('input[name=password]')?.value === 'SYNTHETIC-ONLY-password-43!'"), `${browserName} dynamic form fill using selected similar username`, 30_000);
        assert.equal(await evaluate(browser, pageSession, "document.querySelector('#login').dataset.submitted === 'true'"), false);
        const lookalikeUrl = `https://localhost.evil.test:${new URL(origin).port}/login`;
        currentPageUrl = lookalikeUrl;
        await browser.send("Page.navigate", { url: lookalikeUrl }, pageSession);
        await waitFor(async () => await evaluate(browser, pageSession, "location.hostname === 'localhost.evil.test'"), `${browserName} HTTPS lookalike origin`);
        await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
        popup = await openPopup(); popupTargetId = popup.targetId; popupSession = popup.sessionId;
        await waitFor(async () => await evaluate(browser, popupSession, "globalThis.__pocketVaultE2EPopupReady === true"), `${browserName} popup on lookalike origin`);
        await evaluate(browser, popupSession, "document.querySelector('#refresh-credentials').click()", { userGesture: true });
        await waitFor(async () => { await ensurePopup(); return (await evaluate(browser, popupSession, "document.querySelector('#credentials-status').textContent")) !== "A procurar credenciais…"; }, `${browserName} lookalike origin decision`, 30_000);
        assert.equal(await evaluate(browser, popupSession, "document.querySelector('#credentials-list').children.length"), 0);
        if (inlineIconE2E) {
            // ADR-0107: ícone nos campos de login, com o cofre sintético desbloqueado e Chrome real. Dados só sintéticos.
            const securityLogs = [];
            browser.on("Log.entryAdded", (params, sessionId) => { if (sessionId === pageSession && /Content Security Policy|Refused to|violat/i.test(params.entry?.text ?? "")) securityLogs.push(params.entry.text); });
            await browser.send("Log.enable", {}, pageSession);
            const menuTitle = popupLabel("inlineMenuDocTitle");
            const menuFrameSelector = `iframe[title="${menuTitle}"]`;

            await clickElement(browser, popupSession, "#nav-settings", popupTargetId);
            await waitFor(async () => await evaluate(browser, popupSession, `!document.querySelector('#inline-icon-enabled').disabled && document.querySelector('#inline-icon-message').textContent === ${JSON.stringify(popupLabel("inlineSettingsOff"))}`), `${browserName} inline-icon settings available and off by default`);
            assert.equal(await evaluate(browser, popupSession, "document.querySelector('#inline-icon-enabled').checked"), false);
            await clickElement(browser, popupSession, "#inline-icon-enabled", popupTargetId);
            await waitFor(async () => await evaluate(browser, popupSession, `document.querySelector('#inline-icon-enabled').checked && document.querySelector('#inline-icon-message').textContent === ${JSON.stringify(popupLabel("inlineSettingsOn"))}`), `${browserName} explicit inline-icon opt-in`);
            scenarioResults.push({ scenario: "inline icon is off by default and turns on only by the settings switch", result: "PASS" });
            for (const target of (await targets()).filter(candidate => candidate.type === "page" && candidate.url === popupUrl)) await browser.send("Target.closeTarget", { targetId: target.targetId });

            const openInlinePage = async pathName => {
                currentPageUrl = `${origin}${pathName}`;
                await browser.send("Page.navigate", { url: currentPageUrl }, pageSession);
                await waitFor(async () => await evaluate(browser, pageSession, `location.pathname === ${JSON.stringify(pathName)}`), `${browserName} inline page ${pathName}`);
                await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
                await browser.send("Page.bringToFront", {}, pageSession);
                await waitFor(async () => await evaluate(browser, pageSession, "document.visibilityState === 'visible' && document.hasFocus()"), `${browserName} focused inline page`);
            };
            // `selector` é um seletor CSS do documento ou { expr } com uma expressão JS que devolve o elemento (p. ex. dentro de um shadow root).
            const targetExpr = selector => typeof selector === "string" ? `document.querySelector(${JSON.stringify(selector)})` : selector.expr;
            const iconPoint = selector => evaluate(browser, pageSession, `(()=>{const r=(${targetExpr(selector)}).getBoundingClientRect();return {x:Math.round(r.right-17),y:Math.round(r.top+r.height/2)}})()`);
            // O botão vive num shadow DOM fechado: a sua presença vê-se porque o elemento no ponto deixa de ser o <input> (ou o anfitrião do shadow root da página).
            const waitForIcon = async selector => {
                // Páginas que criam os campos mais tarde (SPA): espera primeiro pelo próprio campo.
                await waitFor(async () => await evaluate(browser, pageSession, `!!(${targetExpr(selector)})`), `${browserName} target field present`);
                const point = await iconPoint(selector);
                await waitFor(async () => await evaluate(browser, pageSession, `!["INPUT","LOGIN-BOX"].includes(document.elementFromPoint(${point.x}, ${point.y})?.tagName)`), `${browserName} inline icon on ${typeof selector === "string" ? selector : "expression"}`);
                return point;
            };
            const clickPoint = async point => {
                for (const params of [{ type: "mouseMoved", ...point }, { type: "mousePressed", ...point, button: "left", clickCount: 1 }, { type: "mouseReleased", ...point, button: "left", clickCount: 1 }])
                    await browser.send("Input.dispatchMouseEvent", params, pageSession);
            };
            const openMenu = async (selector, kind) => {
                await clickPoint(await waitForIcon(selector));
                // O alvo do iframe pode ser substituído quando o Chrome o põe noutro processo: volta a procurar e a anexar até estar pronto.
                return await waitFor(async () => {
                    const target = (await targets()).find(candidate => candidate.type === "iframe" && candidate.url === `${extensionOrigin}/inline/menu.html#${kind}`);
                    if (!target) return false;
                    try {
                        const sessionId = await attach(browser, target.targetId);
                        return (await evaluate(browser, sessionId, "document.readyState === 'complete' && !document.querySelector('#menu').hidden")) ? sessionId : false;
                    } catch { return false; }
                }, `${browserName} inline menu rendered (${kind})`, 20_000);
            };
            const menuGone = description => waitFor(async () => !(await evaluate(browser, pageSession, `!!document.querySelector('${menuFrameSelector}')`)), description, 8_000);

            // 1) Login: lista só as credenciais do site (nunca passwords), preenche por escolha explícita e não submete.
            await openInlinePage("/inline-login");
            let menuSession = await openMenu("input[name=username]", "login");
            await waitFor(async () => (await evaluate(browser, menuSession, "document.querySelectorAll('#menu-list .entry').length")) === 2, `${browserName} inline credential list`, 30_000);
            const listing = await evaluate(browser, menuSession, "({ title: document.querySelector('#menu-title').textContent, text: document.body.innerText })");
            assert.match(listing.title, /form\.synthetic\.test/);
            assert.doesNotMatch(listing.text, /SYNTHETIC-ONLY/);
            const frameBox = await evaluate(browser, pageSession, `(()=>{const frame=document.querySelector('${menuFrameSelector}');const field=document.querySelector('input[name=username]').getBoundingClientRect();const r=frame.getBoundingClientRect();return {top:r.top,fieldBottom:field.bottom,left:r.left,width:r.width,inViewport:r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=innerHeight}})()`);
            assert.ok(frameBox.inViewport && frameBox.top >= frameBox.fieldBottom, `menu should sit under the field: ${JSON.stringify(frameBox)}`);
            await clickEmbeddedElement(browser, pageSession, menuSession, "#menu-list li:nth-child(1) .entry", menuTitle);
            await waitFor(async () => await evaluate(browser, pageSession, "document.querySelector('input[name=username]')?.value === 'ana.synthetic@example.test' && document.querySelector('input[name=password]')?.value === 'SYNTHETIC-ONLY-password-42!'"), `${browserName} inline fill of the chosen credential`);
            await menuGone(`${browserName} inline menu closes after filling`);
            assert.equal(await evaluate(browser, pageSession, "document.querySelector('#login').dataset.submitted === 'true'"), false);
            scenarioResults.push({ scenario: "inline icon lists and fills the explicitly chosen credential without submitting", result: "PASS" });

            // 2) Defesas: opacidade alterada pela página fecha o menu; mensagens forjadas pela página são ignoradas; Escape fecha.
            await openInlinePage("/inline-login");
            menuSession = await openMenu("input[name=password]", "login");
            await evaluate(browser, pageSession, `window.postMessage({ type: "pocketvault-inline-menu", action: "close" }, "*")`);
            await delay(800);
            assert.equal(await evaluate(browser, pageSession, `!!document.querySelector('${menuFrameSelector}')`), true, "a forged page message must not close or resize the menu");
            await evaluate(browser, pageSession, `document.querySelector('${menuFrameSelector}').style.setProperty("opacity", "0", "important")`);
            await menuGone(`${browserName} tampered (transparent) inline menu is removed`);
            menuSession = await openMenu("input[name=password]", "login");
            await browser.send("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 }, pageSession);
            await browser.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 }, pageSession);
            await menuGone(`${browserName} Escape closes the inline menu`);
            scenarioResults.push({ scenario: "inline menu ignores forged page messages, closes on tampering and on Escape", result: "PASS" });

            // 3) Criação de conta: password gerada localmente; escrita nos campos só por clique confiável; nunca por postMessage.
            await openInlinePage("/inline-register");
            await evaluate(browser, pageSession, "window.__pocketVaultE2EMessages = []; window.addEventListener('message', event => window.__pocketVaultE2EMessages.push(JSON.stringify(event.data)));");
            menuSession = await openMenu("input[name=pw]", "register");
            const generated = await evaluate(browser, menuSession, "document.querySelector('#menu-generated').textContent");
            assert.equal(generated.length, 20);
            assert.match(generated, /[A-Z]/); assert.match(generated, /[a-z]/); assert.match(generated, /\d/); assert.match(generated, /[^A-Za-z0-9]/);
            assert.equal(await evaluate(browser, pageSession, "document.querySelector('input[name=pw]').value === ''"), true, "nothing is written before the user chooses");
            await clickEmbeddedElement(browser, pageSession, menuSession, "#menu-use", menuTitle);
            await waitFor(async () => await evaluate(browser, pageSession, `document.querySelector('input[name=pw]').value === ${JSON.stringify(generated)} && document.querySelector('input[name=pw2]').value === ${JSON.stringify(generated)}`), `${browserName} generated password written to both new-password fields`);
            await menuGone(`${browserName} inline menu closes after using the generated password`);
            const pageMessages = await evaluate(browser, pageSession, "window.__pocketVaultE2EMessages");
            assert.equal(pageMessages.some(message => message.includes(generated)), false, "the generated password must never be posted to the page");
            assert.equal(await evaluate(browser, pageSession, "document.querySelector('input[name=email]').value"), "");
            scenarioResults.push({ scenario: "inline icon suggests a locally generated password and writes it only after a trusted choice", result: "PASS" });

            // 4) CSP estrita da página: o ícone (sem <style> nem estilos em linha) e o menu continuam a funcionar.
            await openInlinePage("/inline-csp");
            menuSession = await openMenu("input[name=username]", "login");
            await waitFor(async () => (await evaluate(browser, menuSession, "document.querySelectorAll('#menu-list .entry').length")) === 2, `${browserName} inline menu under a strict page CSP`, 30_000);
            assert.deepEqual(securityLogs.filter(text => text.includes(extensionOrigin) || /pocketvault/i.test(text)), [], "the page CSP must not report violations caused by the extension");
            await evaluate(browser, pageSession, `document.querySelector('${menuFrameSelector}').remove()`);
            scenarioResults.push({ scenario: "inline icon and menu work under a strict page CSP", result: "PASS", unrelatedSecurityLogs: securityLogs.length });

            // 5) Duas etapas (ADR-0109): 1.ª só o utilizador (a password nem chega à página); a página troca o campo; 2.ª só a password.
            await openInlinePage("/inline-twostep");
            menuSession = await openMenu("input[name=identifier]", "login");
            await waitFor(async () => (await evaluate(browser, menuSession, "document.querySelectorAll('#menu-list .entry').length")) === 2, `${browserName} two-step credential list`, 30_000);
            await clickEmbeddedElement(browser, pageSession, menuSession, "#menu-list li:nth-child(1) .entry", menuTitle);
            await waitFor(async () => await evaluate(browser, pageSession, "window.__events.includes('identifier')"), `${browserName} two-step username step filled`);
            await waitFor(async () => await evaluate(browser, pageSession, "!!document.querySelector('input[name=password]')"), `${browserName} two-step page swaps to the password step`);
            assert.equal(await evaluate(browser, pageSession, "document.body.innerHTML.includes('SYNTHETIC-ONLY') || JSON.stringify(window.__events).includes('SYNTHETIC-ONLY')"), false, "the password must not reach the page in the first step");
            await menuGone(`${browserName} two-step menu closes by itself after the username step`);
            menuSession = await openMenu("input[name=password]", "login");
            await waitFor(async () => (await evaluate(browser, menuSession, "document.querySelectorAll('#menu-list .entry').length")) === 2, `${browserName} two-step second credential list`, 30_000);
            await clickEmbeddedElement(browser, pageSession, menuSession, "#menu-list li:nth-child(1) .entry", menuTitle);
            await waitFor(async () => await evaluate(browser, pageSession, "document.querySelector('input[name=password]')?.value === 'SYNTHETIC-ONLY-password-42!'"), `${browserName} two-step password step filled`);
            scenarioResults.push({ scenario: "two-step login fills the username first (password withheld) and the password on the second step", result: "PASS" });

            // 6) Campos soltos (sem <form>) criados depois do arranque por uma SPA.
            await openInlinePage("/inline-spa");
            menuSession = await openMenu("input[name=user]", "login");
            await waitFor(async () => (await evaluate(browser, menuSession, "document.querySelectorAll('#menu-list .entry').length")) === 2, `${browserName} formless SPA credential list`, 30_000);
            await clickEmbeddedElement(browser, pageSession, menuSession, "#menu-list li:nth-child(1) .entry", menuTitle);
            await waitFor(async () => await evaluate(browser, pageSession, "document.querySelector('input[name=user]')?.value === 'ana.synthetic@example.test' && document.querySelector('input[name=pw]')?.value === 'SYNTHETIC-ONLY-password-42!'"), `${browserName} formless SPA fill`);
            scenarioResults.push({ scenario: "formless fields created late by a SPA get the icon and are filled", result: "PASS" });

            // 7) Shadow DOM aberto.
            await openInlinePage("/inline-shadow");
            const shadowUser = { expr: "document.querySelector('login-box').shadowRoot.querySelector('input[name=username]')" };
            menuSession = await openMenu(shadowUser, "login");
            await waitFor(async () => (await evaluate(browser, menuSession, "document.querySelectorAll('#menu-list .entry').length")) === 2, `${browserName} open shadow root credential list`, 30_000);
            await clickEmbeddedElement(browser, pageSession, menuSession, "#menu-list li:nth-child(1) .entry", menuTitle);
            await waitFor(async () => await evaluate(browser, pageSession, "(()=>{const r=document.querySelector('login-box').shadowRoot;return r.querySelector('input[name=username]').value==='ana.synthetic@example.test'&&r.querySelector('input[name=password]').value==='SYNTHETIC-ONLY-password-42!'})()"), `${browserName} open shadow root fill`);
            scenarioResults.push({ scenario: "login inside an open shadow root gets the icon and is filled", result: "PASS" });

            // 8) iframe do mesmo site: continua sem ícone nem preenchimento (decisão do ADR-0107: só frame de topo).
            await openInlinePage("/inline-iframe");
            await delay(1500);
            const frameProbe = await evaluate(browser, pageSession, "(()=>{const frame=document.querySelector('#inner');const r=frame.contentDocument.querySelector('input[name=username]').getBoundingClientRect();const f=frame.getBoundingClientRect();return {x:Math.round(f.left+r.right-17),y:Math.round(f.top+r.top+r.height/2)}})()");
            assert.equal(await evaluate(browser, pageSession, `document.elementFromPoint(${frameProbe.x}, ${frameProbe.y})?.tagName`), "IFRAME", "no icon may be drawn over a same-site iframe field");
            scenarioResults.push({ scenario: "same-site iframe fields get no icon (top frame only)", result: "PASS" });
        }
        if (savePromptE2E) {
            await clickElement(browser, popupSession, "#nav-settings", popupTargetId);
            await waitFor(async () => await evaluate(browser, popupSession, `!document.querySelector('#save-prompt-enabled').disabled && document.querySelector('#save-prompt-message').textContent === ${JSON.stringify(popupLabel("saveSettingsOff"))}`), `${browserName} save-prompt settings available`);
            await clickElement(browser, popupSession, "#save-prompt-enabled", popupTargetId);
            await waitFor(async () => await evaluate(browser, popupSession, `document.querySelector('#save-prompt-enabled').checked && document.querySelector('#save-prompt-message').textContent === ${JSON.stringify(popupLabel("saveSettingsOn"))}`), `${browserName} explicit save-prompt opt-in`);

            const closeCurrentPopups = async () => {
                for (const target of (await targets()).filter(candidate => candidate.type === "page" && candidate.url === popupUrl))
                    await browser.send("Target.closeTarget", { targetId: target.targetId });
            };
            const navigatePage = async pathName => {
                await closeCurrentPopups();
                currentPageUrl = `${origin}${pathName}`;
                await browser.send("Page.navigate", { url: currentPageUrl }, pageSession);
                await waitFor(async () => await evaluate(browser, pageSession, `location.href.startsWith(${JSON.stringify(currentPageUrl)})`), `${browserName} synthetic save page ${pathName}`);
                await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
                await browser.send("Page.bringToFront", {}, pageSession);
                // Depois de fechar o popup da barra de ferramentas o Chrome 159 deixa o separador sem foco do sistema
                // (document.hasFocus() falso, sem que a página tenha defeito). A emulação de foco do CDP restabelece-o.
                await browser.send("Emulation.setFocusEmulationEnabled", { enabled: true }, pageSession);
                await waitFor(async () => await evaluate(browser, pageSession, "document.visibilityState === 'visible' && document.hasFocus()"), `${browserName} focused save page`);
            };
            const listenForSaveResult = async () => evaluate(browser, pageSession, `(() => {
                window.__pocketVaultE2ESaveResult = null;
                window.__pocketVaultE2ESaveActions = [];
                window.__pocketVaultE2EGateEvents = [];
                window.addEventListener("message", event => {
                    if (event.origin === ${JSON.stringify(extensionOrigin)} && event.data?.type === "pocketvault-save-prompt-e2e")
                        window.__pocketVaultE2ESaveResult = { state: event.data.state, text: event.data.text };
                    if (event.origin === ${JSON.stringify(extensionOrigin)} && event.data?.type === "pocketvault-save-prompt-e2e-action")
                        window.__pocketVaultE2ESaveActions.push({ action: event.data.action, trusted: event.data.trusted, allowed: event.data.allowed });
                    if (event.origin === ${JSON.stringify(extensionOrigin)} && event.data?.type === "pocketvault-save-prompt-e2e-gate") {
                        window.__pocketVaultE2EGateEvents.push(event.data);
                        if (window.__pocketVaultE2EGateEvents.length > 100) window.__pocketVaultE2EGateEvents.shift();
                    }
                });
            })()`);
            const submitSyntheticLogin = async (pathName, username, password) => {
                await navigatePage(pathName);
                await waitForNoPrompt(`${browserName} no stale save prompt before ${pathName}`);
                await listenForSaveResult();
                await typeText(browser, pageSession, "#login input[name=username]", username);
                await typeText(browser, pageSession, "#login input[name=password]", password);
            await evaluate(browser, pageSession, `window.__pocketVaultE2EClickTrusted = null; window.__pocketVaultE2ESubmitTrusted = null; window.__pocketVaultE2EInputEvents = []; for (const type of ["pointerdown", "mousedown", "pointerup", "mouseup", "click", "submit"]) document.addEventListener(type, event => { if (event.target?.closest?.("#login")) window.__pocketVaultE2EInputEvents.push({ type, trusted: event.isTrusted === true, target: event.target.tagName, id: event.target.id ?? "" }); }, true); document.addEventListener("click", event => { if (event.target?.matches?.('#login button[type="submit"]')) window.__pocketVaultE2EClickTrusted = event.isTrusted === true; }, true); document.addEventListener("submit", event => { if (event.target?.id === "login") window.__pocketVaultE2ESubmitTrusted = event.isTrusted === true; }, true);`);
                await clickElement(browser, pageSession, "#login button[type=submit]", pageTarget.targetId);
                try { await waitFor(async () => await evaluate(browser, pageSession, "!document.querySelector('#login')"), `${browserName} trusted synthetic form submit`); }
                catch (error) {
                    const diagnostic = await evaluate(browser, pageSession, "(()=>{const form=document.querySelector('#login'),button=form?.querySelector('button[type=submit]'),rect=button?.getBoundingClientRect();return {url:location.pathname,formPresent:!!form,formValid:form?.checkValidity()??null,clickTrusted:window.__pocketVaultE2EClickTrusted,submitTrusted:window.__pocketVaultE2ESubmitTrusted,inputEvents:window.__pocketVaultE2EInputEvents,buttonVisible:!!rect&&rect.width>0&&rect.height>0,buttonDisabled:button?.disabled??null,elementAtButtonCenter:document.elementFromPoint(rect?.x+rect?.width/2,rect?.y+rect?.height/2)?.outerHTML?.slice(0,160)??null,activeElement:{tag:document.activeElement?.tagName,type:document.activeElement?.type??null}}})()");
                    throw new Error(`${error.message}; syntheticSubmit=${JSON.stringify(diagnostic)}`);
                }
            };
            const waitForPrompt = async () => {
                let target;
                try { target = await waitFor(async () => (await targets()).find(candidate => candidate.type === "iframe" && candidate.url === `${extensionOrigin}/save-prompt/bar.html`), `${browserName} real save-prompt iframe`, 30_000); }
                catch (error) {
                    // Diagnóstico sem dados sensíveis: só contagens e tipos de alvo, nunca valores de campos.
                    const page = await evaluate(browser, pageSession, "({path:location.pathname,iframes:document.querySelectorAll('iframe').length,activation:navigator.userActivation?.isActive,events:(window.__pocketVaultE2EInputEvents||[]).map(e=>e.type+':'+e.trusted)})").catch(() => null);
                    const workerTarget = (await targets()).find(candidate => candidate.type === "service_worker");
                    const workerState = workerTarget ? await evaluate(browser, await attachWorker(browser, workerTarget.targetId), "(async()=>({scripts:(await chrome.scripting.getRegisteredContentScripts()).map(x=>({id:x.id,matches:x.matches})),perm:(await chrome.permissions.getAll()).origins,session:Object.keys(await chrome.storage.session.get(null)),local:Object.keys(await chrome.storage.local.get(null)),trace:globalThis.__pocketVaultE2ETrace}))()").catch(e => String(e.message)) : null;
                    throw new Error(`${error.message}; worker=${JSON.stringify(workerState)}; page=${JSON.stringify(page)}; targets=${JSON.stringify((await targets()).map(({ type, url }) => ({ type, url: url.slice(0, 80) })))}`);
                }
                const sessionId = await attach(browser, target.targetId);
                await waitFor(async () => await evaluate(browser, sessionId, "document.readyState === 'complete' && !document.querySelector('#prompt').hidden"), `${browserName} claimed save-prompt offer`, 15_000);
                if (evidenceDirectory) {
                    await delay(600);
                    const card = await browser.send("Page.captureScreenshot", { format: "png" }, pageSession);
                    await writeFile(path.join(evidenceDirectory, `${browserName}-save-card-${Date.now()}.png`), Buffer.from(card.data, "base64"));
                }
                return { targetId: target.targetId, sessionId };
            };
            const waitForNoPrompt = async description => {
                await delay(2_500);
                assert.equal(await evaluate(browser, pageSession, `!!document.querySelector('iframe[title="${popupLabel("barDocTitle")}"]')`), false, description);
            };
            const finishPrompt = async (frame, selector) => {
                const expectedAction = ({ "#action-save": "SAVE", "#action-update": "UPDATE", "#action-not-now": "NOT_NOW", "#action-close": "CLOSE" })[selector];
                const previousActions = await evaluate(browser, pageSession, "window.__pocketVaultE2ESaveActions?.length ?? 0");
                await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
                // As ações secundárias vivem no menu «⋯»: abre-se primeiro (clique confiável; abrir o menu não decide nada).
                if (["#action-not-now", "#action-never", "#action-save-new", "#action-edit"].includes(selector)) await clickEmbeddedElement(browser, pageSession, frame.sessionId, "#action-more");
                await clickEmbeddedElement(browser, pageSession, frame.sessionId, selector);
                await waitFor(async () => await evaluate(browser, pageSession, `window.__pocketVaultE2ESaveActions?.length > ${previousActions}`), `${browserName} trusted save-prompt action event`);
                const action = await evaluate(browser, pageSession, "window.__pocketVaultE2ESaveActions.at(-1) ?? null");
                if (action?.trusted !== true || action?.allowed !== true)
                    throw new Error(`${browserName} save-prompt ${expectedAction} action must be trusted and pass the visibility/dwell gate; previousActions=${previousActions}; gate=${JSON.stringify(await evaluate(browser, pageSession, "window.__pocketVaultE2EGateEvents.slice(-20)"))}`);
            };

            const startWrites = fakeBehavior.entryWriteCount;
            await submitSyntheticLogin("/save-duplicate", "ana.synthetic@example.test", "SYNTHETIC-ONLY-password-42!");
            await waitForNoPrompt(`${browserName} exact duplicate must not prompt`);
            assert.equal(fakeBehavior.entryWriteCount, startWrites);
            scenarioResults.push({ scenario: "duplicate save is suppressed", result: "PASS", serverWrites: fakeBehavior.entryWriteCount });

            fakeBehavior.failNextEntryLookup = true;
            await submitSyntheticLogin("/save-failure", "lookup-failure@example.test", "SYNTHETIC-ONLY-lookup-failure-55!");
            await waitForNoPrompt(`${browserName} failed duplicate lookup must fail closed`);
            assert.equal(fakeBehavior.entryWriteCount, startWrites);
            scenarioResults.push({ scenario: "entry lookup failure fails closed", result: "PASS", serverWrites: fakeBehavior.entryWriteCount });

            await submitSyntheticLogin("/save-cancel", "cancel@example.test", "SYNTHETIC-ONLY-cancel-56!");
            let promptFrame = await waitForPrompt();
            await finishPrompt(promptFrame, "#action-not-now");
            await waitFor(async () => await evaluate(browser, pageSession, "window.__pocketVaultE2ESaveResult?.state === 'DISMISSED'"), `${browserName} cancellation is reported`);
            await waitFor(async () => !(await targets()).some(candidate => candidate.type === "iframe" && candidate.url === `${extensionOrigin}/save-prompt/bar.html`), `${browserName} canceled save prompt closes`);
            assert.equal(fakeBehavior.entryWriteCount, startWrites);
            scenarioResults.push({ scenario: "cancel does not write", result: "PASS", serverWrites: fakeBehavior.entryWriteCount });

            const retryUsername = "retry@example.test";
            const retryPassword = "SYNTHETIC-ONLY-retry-57!";
            fakeBehavior.failNextEntryWrite = true;
            await submitSyntheticLogin("/save-failure", retryUsername, retryPassword);
            promptFrame = await waitForPrompt();
            await finishPrompt(promptFrame, "#action-save");
            // A falha mantém o cartão com «Tentar novamente»; nada foi escrito e a password continua só em memória no worker.
            await waitFor(async () => await evaluate(browser, promptFrame.sessionId, `document.querySelector('#prompt').dataset.state === 'error' && document.querySelector('#prompt-status').textContent === ${JSON.stringify(popupLabel("barResultFailedRetry"))} && document.querySelector('#action-save').textContent === ${JSON.stringify(popupLabel("barRetry"))}`), `${browserName} write failure keeps the card with retry`, 6_000);
            assert.equal(fakeBehavior.entryWriteCount, startWrites);
            assert.equal(fakeBehavior.entryCount, 3);
            scenarioResults.push({ scenario: "server write failure keeps the card with retry and persists nothing", result: "PASS", serverWrites: fakeBehavior.entryWriteCount });

            // Tentar novamente: mesma decisão, sem duplicar.
            await finishPrompt(promptFrame, "#action-save");
            await waitFor(async () => await evaluate(browser, pageSession, `window.__pocketVaultE2ESaveResult?.state === 'SAVED' && window.__pocketVaultE2ESaveResult.text === ${JSON.stringify(popupLabel("barResultSaved"))}`), `${browserName} retry writes the encrypted record`, 6_000);
            assert.equal(fakeBehavior.entryWriteCount, startWrites + 1);
            assert.equal(fakeBehavior.entryCount, 4);
            assert.ok(fakeBehavior.lastSavedRecordId);
            scenarioResults.push({ scenario: "confirmation encrypts and writes one new vault entry", result: "PASS", serverWrites: fakeBehavior.entryWriteCount, plaintextInServerState: false });
            await waitFor(async () => !(await targets()).some(candidate => candidate.type === "iframe" && candidate.url === `${extensionOrigin}/save-prompt/bar.html`), `${browserName} successful save prompt closes`, 8_000);

            await submitSyntheticLogin("/save-retry", retryUsername, retryPassword);
            await waitForNoPrompt(`${browserName} retry after a saved record must not duplicate it`);
            assert.equal(fakeBehavior.entryWriteCount, startWrites + 1);
            assert.equal(fakeBehavior.entryCount, 4);
            scenarioResults.push({ scenario: "repeated save is deduplicated", result: "PASS", serverWrites: fakeBehavior.entryWriteCount });

            await navigatePage("/login?verify-save=1");
            popup = await openPopup(); popupTargetId = popup.targetId; popupSession = popup.sessionId;
            await waitFor(async () => await evaluate(browser, popupSession, "globalThis.__pocketVaultE2EPopupReady === true"), `${browserName} popup after saved entry`);
            await evaluate(browser, popupSession, "document.querySelector('#refresh-credentials').click()", { userGesture: true });
            await waitFor(async () => await evaluate(browser, popupSession, "document.querySelector('#credentials-list').children.length === 3"), `${browserName} saved entry decrypts in the popup`);
            const savedIndex = await evaluate(browser, popupSession, `Array.from(document.querySelectorAll('#credentials-list li')).findIndex(item => item.innerText.includes(${JSON.stringify(retryUsername)}))`);
            assert.ok(Number.isInteger(savedIndex) && savedIndex >= 0, "The popup did not show the saved synthetic account.");
            await clickElement(browser, popupSession, `#credentials-list li:nth-child(${savedIndex + 1}) .button-primary`, popupTargetId);
            await waitFor(async () => await evaluate(browser, pageSession, `document.querySelector('input[name=password]')?.value === ${JSON.stringify(retryPassword)}`), `${browserName} saved entry decrypts and fills the original synthetic password`);
            assert.equal(await evaluate(browser, popupSession, "document.body.innerText.includes('SYNTHETIC-ONLY')"), false);
            scenarioResults.push({ scenario: "saved encrypted entry is listed, decrypted and filled", result: "PASS", popupEntryCount: 3, passwordShownInPopup: false });

            await navigatePage("/save-failure");
            await listenForSaveResult();
            await typeText(browser, pageSession, "#login input[name=username]", "ana.synthetic@example.test");
            await typeText(browser, pageSession, "#login input[name=password]", "SYNTHETIC-ONLY-password-changed-58!");
            await clickElement(browser, pageSession, "#login button[type=submit]", pageTarget.targetId);
            await waitFor(async () => await evaluate(browser, pageSession, "!document.querySelector('#login')"), `${browserName} trusted password update submit`);
            promptFrame = await waitForPrompt();
            assert.equal(await evaluate(browser, promptFrame.sessionId, "!document.querySelector('#action-update').hidden"), true);
            await finishPrompt(promptFrame, "#action-update");
            try {
                await waitFor(async () => await evaluate(browser, promptFrame.sessionId, `document.querySelector('#prompt-status').textContent === ${JSON.stringify(popupLabel("barConfirmNotice"))}`), `${browserName} update requires a second confirmation`);
            } catch (error) {
                const frameState = await evaluate(browser, pageSession, `(()=>{const frame=document.querySelector('iframe[title="${popupLabel("barDocTitle")}"]');if(!frame)return null;const r=frame.getBoundingClientRect();return {connected:frame.isConnected,style:frame.getAttribute('style'),rect:{x:r.x,y:r.y,width:r.width,height:r.height}}})()`);
                const promptTargets = (await targets()).filter(candidate => candidate.type === "iframe" && candidate.url === `${extensionOrigin}/save-prompt/bar.html`).map(({targetId,url})=>({targetId,url}));
                throw new Error(`${error.message}; hostFrame=${JSON.stringify(frameState)}; promptTargets=${JSON.stringify(promptTargets)}; pageResult=${JSON.stringify(await evaluate(browser,pageSession,"window.__pocketVaultE2ESaveResult??null"))}`);
            }
            await finishPrompt(promptFrame, "#action-update");
            try {
                await waitFor(async () => await evaluate(browser, pageSession, `window.__pocketVaultE2ESaveResult?.state === 'UPDATED' && window.__pocketVaultE2ESaveResult.text === ${JSON.stringify(popupLabel("barResultUpdated"))}`), `${browserName} confirmed password update`, 4_500);
            } catch (error) {
                const state = await evaluate(browser, pageSession, "window.__pocketVaultE2ESaveResult ?? null");
                throw new Error(`${error.message}; saveResult=${JSON.stringify(state)}; api=${JSON.stringify(fakeApiRequests.slice(-8).map((path,index)=>({path,response:fakeApiResponses.slice(-8)[index]?.status??null})))}; writes=${fakeBehavior.entryWriteCount}; updateId=${fakeBehavior.lastUpdatedRecordId ? "present" : "absent"}`);
            }
            assert.equal(fakeBehavior.entryWriteCount, startWrites + 2);
            assert.ok(fakeBehavior.lastUpdatedRecordId);
            scenarioResults.push({ scenario: "existing credential update uses a second confirmation and revision write", result: "PASS", serverWrites: fakeBehavior.entryWriteCount });
            await waitFor(async () => !(await targets()).some(candidate => candidate.type === "iframe" && candidate.url === `${extensionOrigin}/save-prompt/bar.html`), `${browserName} update prompt closes`, 8_000);
        }
        currentPageUrl = `${origin}/login?lock-flight=1`;
        await browser.send("Page.navigate", { url: currentPageUrl }, pageSession);
        await waitFor(async () => await evaluate(browser, pageSession, "location.search === '?lock-flight=1'"), `${browserName} lock-during-search page`);
        await browser.send("Target.activateTarget", { targetId: pageTarget.targetId });
        popup = await openPopup(); popupTargetId = popup.targetId; popupSession = popup.sessionId;
        await waitFor(async () => await evaluate(browser, popupSession, "globalThis.__pocketVaultE2EPopupReady === true"), `${browserName} popup for lock-during-search`);
        const expectedMatchingEntries = savePromptE2E ? 3 : 2;
        await waitFor(async () => await evaluate(browser, popupSession, `document.querySelector('#vault-status').textContent === ${JSON.stringify(popupLabel("vaultUnlocked"))} && document.querySelector('#credentials-list').children.length === ${expectedMatchingEntries}`), `${browserName} unlocked entry list before lock`);
        const previousListCount = await evaluate(browser, workerSession, "globalThis.__pocketVaultE2EWorkerResponseCount ?? 0");
        const listBarrier = armEntryResponseBarrier();
        try {
            await evaluate(browser, popupSession, "document.querySelector('#refresh-credentials').click()", { userGesture: true });
            await waitForSignal(listBarrier.requestReached, `${browserName} delayed list entry request`);
            await evaluate(browser, popupSession, "document.querySelector('#nav-settings').click()", { userGesture: true });
            await clickElement(browser, popupSession, "#lock", popupTargetId);
            await waitFor(async () => { await ensurePopup(); return await evaluate(browser, popupSession, `document.querySelector('#vault-status').textContent === ${JSON.stringify(popupLabel("vaultLocked"))} && document.querySelector('#credentials-list').children.length === 0`); }, `${browserName} immediate locked empty state`);
        } finally { listBarrier.release(); }
        await waitFor(async () => (await evaluate(browser, workerSession, `(globalThis.__pocketVaultE2EWorkerResponseCount ?? 0) > ${previousListCount}`)), `${browserName} delayed search completion after lock`);
        const lockedListResponse = await evaluate(browser, workerSession, "(globalThis.__pocketVaultE2EWorkerResponses ?? []).at(-1) ?? null");
        const failedClosed = lockedListResponse?.responseError === "INVALID_MESSAGE" && lockedListResponse.entryCount === null;
        const emptyLockedResult = lockedListResponse?.responseOk === true && ["LOCKED", "STALE"].includes(lockedListResponse.responseState) && lockedListResponse.entryCount === 0;
        assert.ok(failedClosed || emptyLockedResult,
            `${browserName} must not expose credentials after a lock during list: ${JSON.stringify(lockedListResponse)}`);
        await ensurePopup();
        const lockedPopupState = await evaluate(browser, popupSession, "({vault:document.querySelector('#vault-status').textContent,entryCount:document.querySelector('#credentials-list').children.length,passwordInputs:document.querySelectorAll('#credentials-list input[type=password]').length,containsSyntheticPassword:document.body.innerText.includes('SYNTHETIC-ONLY')})");
        assert.deepEqual(lockedPopupState, { vault: popupLabel("vaultLocked"), entryCount: 0, passwordInputs: 0, containsSyntheticPassword: false });
        for (const scheme of ["light", "dark"]) {
            await browser.send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: scheme }] }, popupSession);
            const screenshot = await browser.send("Page.captureScreenshot", { format: "png", captureBeyondViewport: true }, popupSession);
            await writeFile(path.join(screenshotsRoot, `autofill-${browserName}-locked-${scheme}.png`), Buffer.from(screenshot.data, "base64"), { flag: "wx" });
        }
        await writeFile(path.join(screenshotsRoot, `${browserName}-locked-metadata.json`), `${JSON.stringify({ browser: browserVersion.product, viewport: await evaluate(browser, popupSession, "({width:innerWidth,height:innerHeight})"), state: "signed in; vault locked during delayed search", syntheticEntryCount: 3, listResponseState: lockedListResponse.responseState, entryCount: lockedPopupState.entryCount, passwordInputs: lockedPopupState.passwordInputs, result: "PASS" }, null, 2)}\n`, { flag: "wx" });
        scenarioResults.push({ scenario: "lock during delayed search", result: "PASS", responseState: lockedListResponse.responseState, entriesAfterLock: lockedListResponse.entryCount, passwordInputsAfterLock: lockedPopupState.passwordInputs });
        const csp = await evaluate(browser, popupSession, "chrome.runtime.getManifest().content_security_policy.extension_pages");
        assert.doesNotMatch(csp, /unsafe-inline|(?<!wasm-)unsafe-eval/);
        const manifest = JSON.parse(await readFile(path.join(extensionPath, "manifest.json"), "utf8"));
        assert.ok(manifest.permissions.includes("activeTab") && manifest.permissions.includes("scripting"));
        const storage = await evaluate(browser, popupSession, "Promise.all([chrome.storage.local.get(null), chrome.storage.session.get(null)]).then(values=>JSON.stringify(values))");
        assert.equal(storage.includes("SYNTHETIC-ONLY-password-42!"), false);
        assert.equal(storage.includes(fixturePassword), false);
        await offscreenState();
        const offscreenDiagnostics = offscreenSession ? await evaluate(browser, offscreenSession, "globalThis.__pocketVaultE2EOffscreenDiagnostics ?? []") : [];
        console.log(`${browserName} (${browserVersion.product}): synthetic sign-in, unlock, two-match listing, selected HTTPS autofill, navigation cancellation, dynamic form, lookalike rejection, lock during delayed search, CSP, and storage checks passed; viewport=${JSON.stringify(await evaluate(browser, popupSession, "({width:innerWidth,height:innerHeight})"))}.`);
        return { browser: browserVersion.product, viewport: await evaluate(browser, popupSession, "({width:innerWidth,height:innerHeight})"), scenarioResults };
    } finally {
        if (browser) {
            try { await browser.send("Browser.close"); } catch {}
            browser.close();
        }
        if (child.exitCode === null) await Promise.race([new Promise(resolve => child.once("exit", resolve)), delay(3_000)]);
        if (child.exitCode === null) {
            spawnSync("taskkill.exe", ["/PID", String(child.pid), "/T", "/F"], { windowsHide: true, stdio: "ignore" });
            child.kill();
            await Promise.race([new Promise(resolve => child.once("exit", resolve)), delay(3_000)]);
        }
        await rm(profileRoot, { recursive: true, force: true, maxRetries: 8, retryDelay: 500 });
    }
}

const tempRoot = await mkdtemp(path.join(tmpdir(), "PocketVault-autofill-fixture-"));
let server;
try {
    const keyPath = path.join(tempRoot, "localhost-key.pem");
    const certPath = path.join(tempRoot, "localhost-cert.pem");
    const generatedCert = spawnSync(openssl, ["req", "-x509", "-newkey", "rsa:2048", "-nodes", "-keyout", keyPath, "-out", certPath, "-days", "1", "-subj", "/CN=localhost", "-addext", "subjectAltName=DNS:localhost,DNS:localhost.evil.test,DNS:form.synthetic.test"], { encoding: "utf8", windowsHide: true });
    if (generatedCert.status !== 0) throw new Error("Could not create the temporary synthetic HTTPS certificate.");
    const key = await readFile(keyPath);
    const cert = await readFile(certPath);
    let origin;
    let pageOrigin;
    let vault;
    let fakeWebHandler;
    fakeApiRequests = [];
    fakeApiResponses = [];
    server = createHttpsServer({ key, cert }, (request, response) => {
        const requestPath = new URL(request.url, origin).pathname;
        response.once("finish", () => fakeApiResponses.push({ method: request.method, path: requestPath, status: response.statusCode }));
        void fakeWebHandler(request, response, origin).catch(() => { if (!response.headersSent && !response.destroyed) response.writeHead(500); if (!response.destroyed) response.end(); });
    });
    await new Promise((resolve, reject) => { server.once("error", reject); server.listen(0, resolve); });
    origin = `https://localhost:${server.address().port}`;
    pageOrigin = `https://form.synthetic.test:${server.address().port}`;
    const fixture = createSyntheticUnlockFixture();
    vault = await createSyntheticVault(pageOrigin, fixture);
    fakeApiRequests = [];
    fakeApiResponses = [];
    fakeBehavior = { failNextEntryWrite: false, failNextEntryLookup: false, entryWriteCount: 0, entryCount: vault.entries.length, lastSavedRecordId: null };
    fakeWebHandler = makeFakeWebHandler(vault, request => fakeApiRequests.push(request), { serverOrigin: origin, pageOrigin, behavior: fakeBehavior });
    const build = spawnSync(process.execPath, [path.join(projectRoot, "build.mjs")], {
        cwd: projectRoot, encoding: "utf8", windowsHide: true,
        env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: origin, POCKETVAULT_PUBLIC_CLIENT_ID: "pocketvault-browser-e2e", POCKETVAULT_SAVE_PROMPT: savePromptE2E ? "test" : "off", POCKETVAULT_INLINE_ICON: inlineIconE2E ? "test" : "off" }
    });
    if (build.status !== 0) throw new Error(`Extension E2E build failed: ${build.stderr || build.stdout}`);
    const extensionPath = path.join(tempRoot, "extension-under-test");
    await cp(outputRoot, extensionPath, { recursive: true });
    if (savePromptE2E) {
        const apiPattern = `${origin}/*`;
        const sitePattern = `${pageOrigin}/*`;
        const savePromptOriginsPath = path.join(extensionPath, "save-prompt/origins.js");
        await writeFile(savePromptOriginsPath, `export const SAVE_PROMPT_ORIGINS = Object.freeze([${JSON.stringify(sitePattern)}]);\n`);
        const deploymentPath = path.join(extensionPath, "auth/deployment-config.js");
        const deployment = await readFile(deploymentPath, "utf8");
        if (!deployment.includes("ENTRY_WRITES_CONFIGURED = false")) throw new Error("The isolated save-prompt test build did not start with writes disabled.");
        await writeFile(deploymentPath, deployment.replace("ENTRY_WRITES_CONFIGURED = false", "ENTRY_WRITES_CONFIGURED = true"));
        const manifestPath = path.join(extensionPath, "manifest.json");
        const manifest = JSON.parse(await readFile(manifestPath, "utf8"));
        manifest.host_permissions = [apiPattern, sitePattern];
        manifest.optional_host_permissions = [];
        manifest.web_accessible_resources = [{ resources: ["save-prompt/bar.html"], matches: [sitePattern] }];
        await writeFile(manifestPath, `${JSON.stringify(manifest, null, 2)}\n`);
        const barControllerPath = path.join(extensionPath, "save-prompt/bar-controller.js");
        const barController = await readFile(barControllerPath, "utf8");
        const resultMarker = "        status.textContent = resultMessage(state);";
        if (!barController.includes(resultMarker)) throw new Error("Could not locate the isolated save-prompt result hook.");
        const actionMarker = "        if (!gate.allows(event, action) || finished || busy) return;";
        if (!barController.includes(actionMarker)) throw new Error("Could not locate the isolated save-prompt action hook.");
        const visibilityMarker = "observer = observeBarVisibility(IntersectionObserverType, prompt, (visible, geometry) => gate.onVisibility(visible, geometry));";
        if (!barController.includes(visibilityMarker)) throw new Error("Could not locate the isolated save-prompt visibility hook.");
        const pointerMarker = 'document.addEventListener("pointermove", event => { if (trusted(event)) gate.onPointer(true, event.target ?? null); });';
        if (!barController.includes(pointerMarker)) throw new Error("Could not locate the isolated save-prompt pointer hook.");
        const instrumentedController = barController.replace(resultMarker,
            `${resultMarker}\n        parent.postMessage({ type: "pocketvault-save-prompt-e2e", state, text: status.textContent }, "*");`)
            .replace(actionMarker, `        const allowed = gate.allows(event, action);\n        parent.postMessage({ type: "pocketvault-save-prompt-e2e-action", action, trusted: event?.isTrusted === true, allowed, finished, busy }, "*");\n        if (!allowed || finished || busy) return;`)
            .replace(visibilityMarker, 'observer = observeBarVisibility(IntersectionObserverType, prompt, (visible, geometry) => { gate.onVisibility(visible, geometry); parent.postMessage({ type: "pocketvault-save-prompt-e2e-gate", source: "visibility", visible, geometry, at: performance.now() }, "*"); });')
            .replace(pointerMarker, 'document.addEventListener("pointermove", event => { if (trusted(event)) { gate.onPointer(true, event.target ?? null); parent.postMessage({ type: "pocketvault-save-prompt-e2e-gate", source: "pointermove", target: event.target?.id || event.target?.tagName || "?", at: performance.now() }, "*"); } });');
        await writeFile(barControllerPath, instrumentedController);
    }
    if (inlineIconE2E) {
        // Cópia descartável: só a origem sintética recebe o ícone (as permissões opcionais reais são cobertas pelos testes unitários).
        await writeFile(path.join(extensionPath, "inline/origins.js"), `export const INLINE_ICON_ORIGINS = Object.freeze([${JSON.stringify(`${pageOrigin}/*`)}]);\n`);
    }
    const popupScriptPath = path.join(extensionPath, "popup/index.js");
    const popupScript = await readFile(popupScriptPath, "utf8");
    await writeFile(popupScriptPath, `${popupScript}\nglobalThis.__pocketVaultE2EPopupReady = true;\n`);
    const workerScriptPath = path.join(extensionPath, "worker/index.js");
    const originalWorkerScript = await readFile(workerScriptPath, "utf8");
    const listenerMarker = "api.runtime.onMessage.addListener((message, sender, sendResponse) => {";
    const senderProbe = `if (message && ["GET_STATUS", "GET_VAULT_STATUS"].includes(message.type)) { globalThis.__pocketVaultE2ESenderDiagnostics ??= []; globalThis.__pocketVaultE2ESenderDiagnostics.push({ type: message.type, requestIdLength: typeof message.requestId === "string" ? message.requestId.length : null, senderIdMatchesRuntime: sender?.id === api.runtime.id, senderUrl: typeof sender?.url === "string" ? sender.url : null, expectedPopupUrl: api.runtime.getURL("popup/index.html"), senderTabOwnProperty: !!sender && Object.prototype.hasOwnProperty.call(sender, "tab"), senderTabType: typeof sender?.tab, senderTabUrl: typeof sender?.tab?.url === "string" ? sender.tab.url : null, senderTabId: Number.isInteger(sender?.tab?.id) ? sender.tab.id : null }); if (globalThis.__pocketVaultE2ESenderDiagnostics.length > 10) globalThis.__pocketVaultE2ESenderDiagnostics.shift(); }`;
    if (!originalWorkerScript.includes(listenerMarker)) throw new Error("Could not locate the worker message listener for temporary sender diagnostics.");
    const routeResultMarker = "        void router(message, sender).then(sendResponse, () => sendResponse({ ok: false, requestId: \"\", error: \"OPERATION_FAILED\" }));";
    const routeResultProbe = `        void router(message, sender).then(response => { if (message?.type === "LIST_MATCHING_CREDENTIALS") { globalThis.__pocketVaultE2EWorkerResponseCount = (globalThis.__pocketVaultE2EWorkerResponseCount ?? 0) + 1; globalThis.__pocketVaultE2EWorkerResponses ??= []; globalThis.__pocketVaultE2EWorkerResponses.push({ type: message.type, requestIdLength: typeof message.requestId === "string" ? message.requestId.length : null, responseOk: response?.ok === true, responseState: typeof response?.state === "string" ? response.state : null, responseError: typeof response?.error === "string" ? response.error : null, entryCount: Array.isArray(response?.entries) ? response.entries.length : null }); if (globalThis.__pocketVaultE2EWorkerResponses.length > 10) globalThis.__pocketVaultE2EWorkerResponses.shift(); } if (message?.type === "FILL_CREDENTIAL") { globalThis.__pocketVaultE2EFillResponses ??= []; globalThis.__pocketVaultE2EFillResponses.push({ ok: response?.ok === true, state: typeof response?.state === "string" ? response.state : null }); if (globalThis.__pocketVaultE2EFillResponses.length > 10) globalThis.__pocketVaultE2EFillResponses.shift(); } sendResponse(response); }, () => sendResponse({ ok: false, requestId: "", error: "OPERATION_FAILED" }));`;
    if (!originalWorkerScript.includes(routeResultMarker)) throw new Error("Could not locate worker route response for temporary diagnostics.");
    const unlockMarker = '            const pending = sendOffscreen("UNLOCK_VAULT", { generation: message.generation, operationId: message.operationId, password });';
    const unlockProbe = `            globalThis.__pocketVaultE2EUnlockStarted = { generation: message.generation, passwordPresent: typeof password === "string" && password.length > 0 };\n${unlockMarker}`;
    if (!originalWorkerScript.includes(unlockMarker)) throw new Error("Could not locate the unlock handoff for temporary E2E diagnostics.");
    // Rasto só de tipo/estado das respostas do pedido de guardar (nunca valores de campos), para diagnosticar falhas do ensaio.
    const savePromptMarker = "void savePrompt.handleMessage(message, sender).then(sendResponse, () => sendResponse({ ok: false }));";
    if (savePromptE2E && !originalWorkerScript.includes(savePromptMarker)) throw new Error("Could not locate the save-prompt handoff for temporary E2E diagnostics.");
    const savePromptTrace = 'void savePrompt.handleMessage(message, sender).then(response => { (globalThis.__pocketVaultE2ETrace ??= []).push({ type: message.type, ok: response?.ok, state: response?.state, show: response?.show }); sendResponse(response); }, () => sendResponse({ ok: false }));';
    await writeFile(workerScriptPath, originalWorkerScript.replace(listenerMarker, `${listenerMarker}\n        ${senderProbe}`).replace(routeResultMarker, routeResultProbe).replace(unlockMarker, unlockProbe).replace(savePromptMarker, savePromptE2E ? savePromptTrace : savePromptMarker));
    const routerScriptPath = path.join(extensionPath, "worker/message-router.js");
    let routerScript = await readFile(routerScriptPath, "utf8");
    const routerImport = 'import { PREPARED_UNLOCK_TTL_MS } from "../protocol/messages.js";';
    if (!routerScript.includes(routerImport)) throw new Error("Could not locate router import for temporary diagnostics.");
    routerScript = routerScript.replace(routerImport, 'import { PREPARED_UNLOCK_TTL_MS, POPUP_MESSAGE_TYPES } from "../protocol/messages.js";');
    const validationMarker = "        const message = popupMessage ?? menuMessage;";
    const validationProbe = `${validationMarker}\n        const diagnostic = ["GET_STATUS", "GET_VAULT_STATUS"].includes(rawMessage?.type) ? { type: rawMessage.type, requestIdLength: typeof rawMessage.requestId === "string" ? rawMessage.requestId.length : null, unknownType: !POPUP_MESSAGE_TYPES.includes(rawMessage?.type), schemaValid: Boolean(message), invalidSchema: !message && POPUP_MESSAGE_TYPES.includes(rawMessage?.type), replayedRequestId: Boolean(message) && seen.has(message.requestId), staleGeneration: Boolean(message) && message.generation !== undefined && message.generation !== getGeneration(), currentGeneration: getGeneration(), missingHandler: false, handlerError: false, handlerResultHasStatus: null, branch: "ROUTER_PENDING" } : null;\n        if (diagnostic) { globalThis.__pocketVaultE2ERouterDiagnostics ??= []; globalThis.__pocketVaultE2ERouterDiagnostics.push(diagnostic); if (globalThis.__pocketVaultE2ERouterDiagnostics.length > 10) globalThis.__pocketVaultE2ERouterDiagnostics.shift(); }`;
    if (!routerScript.includes(validationMarker)) throw new Error("Could not locate router validation for temporary diagnostics.");
    routerScript = routerScript.replace(validationMarker, validationProbe);
    const invalidBranch = "        if (!message || seen.has(message.requestId) || (message.generation !== undefined && message.generation !== getGeneration())) {";
    const invalidBranchProbe = `${invalidBranch}\n            if (diagnostic) diagnostic.branch = !message ? (diagnostic.unknownType ? "UNKNOWN_TYPE" : "INVALID_SCHEMA") : seen.has(message.requestId) ? "REPLAYED_REQUEST_ID" : "STALE_GENERATION";`;
    if (!routerScript.includes(invalidBranch)) throw new Error("Could not locate router rejection branch for temporary diagnostics.");
    routerScript = routerScript.replace(invalidBranch, invalidBranchProbe);
    const missingHandler = "        if (typeof handler !== \"function\") return { ok: false, requestId: message.requestId, error: FAILURE };";
    const missingHandlerProbe = `        if (typeof handler !== "function") { if (diagnostic) { diagnostic.missingHandler = true; diagnostic.branch = "MISSING_HANDLER"; } return { ok: false, requestId: message.requestId, error: FAILURE }; }`;
    if (!routerScript.includes(missingHandler)) throw new Error("Could not locate missing-handler branch for temporary diagnostics.");
    routerScript = routerScript.replace(missingHandler, missingHandlerProbe);
    const handlerResult = "            const result = await handler(message, source);";
    const handlerResultProbe = `${handlerResult}\n            if (diagnostic) { diagnostic.handlerResultHasStatus = typeof result?.status === "string"; diagnostic.branch = "HANDLER_RETURNED"; }`;
    if (!routerScript.includes(handlerResult)) throw new Error("Could not locate generic handler invocation for temporary diagnostics.");
    routerScript = routerScript.replace(handlerResult, handlerResultProbe);
    const handlerCatch = "        } catch { return { ok: false, requestId: message.requestId, error: \"OPERATION_FAILED\" }; }";
    const handlerCatchProbe = "        } catch { if (diagnostic) { diagnostic.handlerError = true; diagnostic.branch = \"HANDLER_ERROR\"; } return { ok: false, requestId: message.requestId, error: \"OPERATION_FAILED\" }; }";
    if (!routerScript.includes(handlerCatch)) throw new Error("Could not locate generic handler catch for temporary diagnostics.");
    routerScript = routerScript.replace(handlerCatch, handlerCatchProbe);
    await writeFile(routerScriptPath, routerScript);
    const offscreenIndexPath = path.join(extensionPath, "offscreen/index.js");
    let offscreenIndex = await readFile(offscreenIndexPath, "utf8");
    offscreenIndex = offscreenIndex.replace("if (api?.runtime) {", "globalThis.__pocketVaultE2EState = () => session?.getVaultStatus() ?? { state: 'MISSING' };\nif (api?.runtime) {");
    await writeFile(offscreenIndexPath, offscreenIndex);
    const offscreenHandlersPath = path.join(extensionPath, "offscreen/handlers.js");
    let offscreenHandlers = (await readFile(offscreenHandlersPath, "utf8")).replace(/\r\n/g, "\n");
    const findHandlerMarker = `        FIND_MATCHING_ENTRIES: async message => {\n            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");\n            return autofill.findMatchingEntries(message);\n        },`;
    const findHandlerProbe = `        FIND_MATCHING_ENTRIES: async message => {\n            const probe = { selectedVaultIdMatches: false, entriesIsArray: Array.isArray(message.entries), entryCountWithinLimit: Array.isArray(message.entries) && message.entries.length <= 1, pageUrlIsString: typeof message.pageUrl === "string", pageUrlWithinLimit: typeof message.pageUrl === "string" && message.pageUrl.length <= 4096, sessionUnlocked: session.isUnlocked === true, requestGenerationIsZero: message.generation === 0, decryptEntryStarted: false, decryptEntrySucceeded: false, credentialMatchCompleted: false };\n            globalThis.__pocketVaultE2EFindProbe = probe;\n            globalThis.__pocketVaultE2EActiveFindProbe = probe;\n            try {\n                probe.selectedVaultIdMatches = session.getVaultId() === message.vaultId.toLowerCase();\n                if (!probe.selectedVaultIdMatches) throw new Error("VAULT_NOT_SELECTED");\n                const result = await autofill.findMatchingEntries(message);\n                probe.credentialMatchCompleted = true;\n                return result;\n            } finally { globalThis.__pocketVaultE2EActiveFindProbe = null; }\n        },`;
    if (!offscreenHandlers.includes(findHandlerMarker)) throw new Error("Could not locate the vault-selection handler for temporary E2E booleans.");
    await writeFile(offscreenHandlersPath, offscreenHandlers.replace(findHandlerMarker, findHandlerProbe));
    const autofillOperationsPath = path.join(extensionPath, "offscreen/autofill-operations.js");
    let autofillOperations = (await readFile(autofillOperationsPath, "utf8")).replace(/\r\n/g, "\n");
    const decodeEntryMarker = "        const id = decodeEntryId(record.entryId);\n        const envelope = decodeBase64Url(record.envelope);";
    const decodeEntryProbe = `        const activeProbe = globalThis.__pocketVaultE2EActiveFindProbe;\n        if (activeProbe) activeProbe.entryIdDecodeStarted = true;\n        const id = decodeEntryId(record.entryId);\n        if (activeProbe) activeProbe.entryIdDecoded = true;\n        if (activeProbe) activeProbe.envelopeDecodeStarted = true;\n        const envelope = decodeBase64Url(record.envelope);\n        if (activeProbe) activeProbe.envelopeDecoded = true;`;
    if (!autofillOperations.includes(decodeEntryMarker)) throw new Error("Could not locate synthetic entry decoding for temporary booleans.");
    autofillOperations = autofillOperations.replace(decodeEntryMarker, decodeEntryProbe);
    const decryptMarker = "            const value = await session.decryptEntry(id, envelope);";
    const decryptProbe = `            const activeProbe = globalThis.__pocketVaultE2EActiveFindProbe;\n            if (activeProbe) { activeProbe.decryptEntryStarted = true; activeProbe.sessionUnlockedAtDecrypt = session.isUnlocked === true; activeProbe.generationMatchesAtDecrypt = generation === getGeneration(); }\n            const value = await session.decryptEntry(id, envelope);\n            if (activeProbe) activeProbe.decryptEntrySucceeded = true;`;
    if (!autofillOperations.includes(decryptMarker)) throw new Error("Could not locate entry decryption for temporary E2E booleans.");
    autofillOperations = autofillOperations.replace(decryptMarker, decryptProbe);
    const matchMarker = "                    if (credentialMatchesPage(entry.url, pageUrl, { allowSubdomains })) {";
    const matchProbe = `                    const credentialMatch = credentialMatchesPage(entry.url, pageUrl, { allowSubdomains });\n                    const activeProbe = globalThis.__pocketVaultE2EActiveFindProbe;\n                    if (activeProbe) activeProbe.credentialMatchCompleted = true;\n                    if (credentialMatch) {`;
    if (!autofillOperations.includes(matchMarker)) throw new Error("Could not locate credential matching for temporary E2E booleans.");
    await writeFile(autofillOperationsPath, autofillOperations.replace(matchMarker, matchProbe));
    const offscreenRouterPath = path.join(extensionPath, "offscreen/message-router.js");
    let offscreenRouterScript = await readFile(offscreenRouterPath, "utf8");
    const ignoredSenderMarker = "        if (!isValidWorkerSender(sender, runtime)) return false;";
    const ignoredSenderProbe = `        if (!isValidWorkerSender(sender, runtime)) { if (message?.type === "FIND_MATCHING_ENTRIES") { globalThis.__pocketVaultE2EOffscreenDiagnostics ??= []; globalThis.__pocketVaultE2EOffscreenDiagnostics.push({ type: message.type, recipientUrl: location.href, senderIsWorker: false, decision: "IGNORED_NON_WORKER" }); if (globalThis.__pocketVaultE2EOffscreenDiagnostics.length > 20) globalThis.__pocketVaultE2EOffscreenDiagnostics.shift(); } return false; }`;
    if (!offscreenRouterScript.includes(ignoredSenderMarker)) throw new Error("Could not locate offscreen sender rejection for temporary diagnostics.");
    offscreenRouterScript = offscreenRouterScript.replace(ignoredSenderMarker, ignoredSenderProbe);
    const offscreenHandlerMarker = "        void route(message, sender).then(sendResponse, () => sendResponse({ ok: false, requestId: \"\", error: \"OPERATION_FAILED\" }));";
    const offscreenHandlerProbe = `        void route(message, sender).then(response => { if (message?.type === "FIND_MATCHING_ENTRIES") { globalThis.__pocketVaultE2EOffscreenDiagnostics ??= []; globalThis.__pocketVaultE2EOffscreenDiagnostics.push({ type: message.type, workerMessageGeneration: Number.isSafeInteger(message.generation) ? message.generation : null, responseType: typeof response?.type === "string" ? response.type : null, responseCode: typeof response?.code === "string" ? response.code : null, responseError: typeof response?.error === "string" ? response.error : null, responseState: typeof response?.state === "string" ? response.state : null, responseGeneration: Number.isSafeInteger(response?.generation) ? response.generation : null }); if (globalThis.__pocketVaultE2EOffscreenDiagnostics.length > 10) globalThis.__pocketVaultE2EOffscreenDiagnostics.shift(); } sendResponse(response); }, () => sendResponse({ ok: false, requestId: "", error: "OPERATION_FAILED" }));`;
    if (!offscreenRouterScript.includes(offscreenHandlerMarker)) throw new Error("Could not locate offscreen worker route for temporary diagnostics.");
    offscreenRouterScript = offscreenRouterScript.replace(offscreenHandlerMarker, offscreenHandlerProbe);
    await writeFile(offscreenRouterPath, offscreenRouterScript);
    const manifestPath = path.join(extensionPath, "manifest.json");
    const manifest = JSON.parse(await readFile(manifestPath, "utf8"));
    manifest.host_permissions = savePromptE2E || inlineIconE2E ? [`${origin}/*`, `${pageOrigin}/*`] : [`${origin}/*`];
    manifest.optional_host_permissions = [];
    if (savePromptE2E) manifest.web_accessible_resources = [{ resources: ["save-prompt/bar.html"], matches: [`${pageOrigin}/*`] }];
    if (inlineIconE2E) manifest.web_accessible_resources = [{ resources: ["inline/menu.html"], matches: [`${pageOrigin}/*`] }];
    await writeFile(manifestPath, `${JSON.stringify(manifest, null, 2)}\n`);
    const evidenceStamp = new Date().toISOString().replaceAll(":", "-").replaceAll(".", "-");
    const screenshotsRoot = evidenceDirectory ? path.resolve(evidenceDirectory) : path.join(repositoryRoot, "docs/academic/evidence/browser-extension-final", evidenceStamp);
    await mkdir(screenshotsRoot, { recursive: true });
    const results = [];
    for (const [name, executable, mode] of selectedBrowsers) {
        try {
            const actual = await executeBrowser(name, executable, mode, pageOrigin, extensionPath, screenshotsRoot, vault.fixture);
            results.push({ browser: name, version: actual?.browser ?? "unknown", viewport: actual?.viewport ?? null, syntheticEntryCount: vault.entries.length, entryPagesRequested: syntheticEntryPageCount, emptyTerminalPagesRequested: syntheticTerminalPageCount, result: "PASS", state: screenshotsOnly ? "signed-out popup" : "synthetic autofill E2E", scenarios: actual?.scenarioResults ?? [] });
        } catch (error) {
            results.push({ browser: name, syntheticEntryCount: vault.entries.length, entryPagesRequested: syntheticEntryPageCount, emptyTerminalPagesRequested: syntheticTerminalPageCount, result: "FAIL", state: screenshotsOnly ? "signed-out popup capture" : "synthetic autofill E2E", diagnostic: sanitizeDiagnostic(error.message).slice(0, 4000) });
            console.error(`${name}: FAIL: ${results.at(-1).diagnostic}`);
        }
    }
    const evidence = { date: new Date().toISOString(), viewport: "measured in each popup capture", syntheticDataOnly: true, personalProfile: false, systemClipboard: false, permissions: savePromptE2E ? "The disposable extension copy grants only the local API and synthetic site origins; SAVE_PROMPT_ORIGINS and web-accessible-resource matches are narrowed to the synthetic site. This does not validate the optional-host permission dialog; unit tests cover request/deny behavior." : "The test copy grants the synthetic HTTPS host through host_permissions; this does not validate optional_host_permissions consent. Unit tests cover request/deny behavior.", results };
    await writeFile(path.join(screenshotsRoot, "results.json"), `${JSON.stringify(evidence, null, 2)}\n`);
    console.log(`E2E evidence: ${screenshotsRoot}; results=${JSON.stringify(results)}`);
    if (results.some(result => result.result !== "PASS")) process.exitCode = 1;
    if (requestedBrowser === "chromium") {
        const chromiumSource = path.join(process.env.LOCALAPPDATA ?? "", "ms-playwright", "chromium-1243", "chrome-win64");
        const chromiumTarget = path.join(tempRoot, "chromium-test-runtime");
        await cp(chromiumSource, chromiumTarget, { recursive: true });
        const localAssembly = path.join(chromiumTarget, "153.0.8010.12");
        await mkdir(localAssembly, { recursive: true });
        await cp(path.join(chromiumTarget, "153.0.8010.12.manifest"), path.join(localAssembly, "153.0.8010.12.manifest"));
        await cp(path.join(chromiumTarget, "chrome_elf.dll"), path.join(localAssembly, "chrome_elf.dll"));
        await executeBrowser("chromium", path.join(chromiumTarget, "chrome.exe"), "cdp", origin, extensionPath, screenshotsRoot, vault.fixture);
    }
} finally {
    if (server?.listening) await new Promise(resolve => server.close(resolve));
    await rm(tempRoot, { recursive: true, force: true });
    if (savePromptE2E || inlineIconE2E) {
        const restoreBuild = spawnSync(process.execPath, [path.join(projectRoot, "build.mjs")], {
            cwd: projectRoot, encoding: "utf8", windowsHide: true,
            env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: "https://vault.example.test", POCKETVAULT_PUBLIC_CLIENT_ID: "synthetic-browser-e2e", POCKETVAULT_SAVE_PROMPT: "off" }
        });
        if (restoreBuild.status !== 0) {
            process.exitCode = 1;
            console.error("The browser test copy was cleaned, but the repository extension dist could not be restored to save-prompt-off with synthetic configuration.");
        }
    }
}
