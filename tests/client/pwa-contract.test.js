// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile, access } from "node:fs/promises";
import test from "node:test";
import vm from "node:vm";
import { createResumeGuard } from "../../src/PocketVault.Web/Client/security/resume-guard.js";

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFile(new URL(path, web), "utf8");

test("o manifest tem identidade, display standalone, cores coerentes e ícones 192/512/maskable que existem", async () => {
    const manifest = JSON.parse(await read("wwwroot/manifest.webmanifest"));
    assert.equal(manifest.name, "PocketVault");
    assert.equal(manifest.display, "standalone");
    assert.equal(manifest.scope, "/");
    assert.ok(manifest.start_url.startsWith("/") && manifest.id.startsWith("/"));
    assert.match(manifest.theme_color, /^#[0-9a-f]{6}$/i);
    assert.match(manifest.background_color, /^#[0-9a-f]{6}$/i);
    const sizes = manifest.icons.map(icon => `${icon.sizes}:${icon.purpose}`);
    for (const wanted of ["192x192:any", "512x512:any", "512x512:maskable"]) assert.ok(sizes.includes(wanted), wanted);
    for (const icon of manifest.icons) await access(new URL(`wwwroot${icon.src}`, web));
    const app = await read("Components/App.razor");
    assert.match(app, /<meta name="theme-color" content="#141518"/);
    assert.equal(manifest.theme_color.toLowerCase(), "#141518");
    assert.match(app, /viewport-fit=cover/);
    assert.match(app, /<link rel="manifest" href="\/manifest\.webmanifest"/);
    assert.match(app, /<link rel="apple-touch-icon" sizes="180x180" href="\/icons\/apple-touch-icon-180\.png"/);
    await access(new URL("wwwroot/icons/apple-touch-icon-180.png", web));
});

async function loadServiceWorker() {
    const source = await read("wwwroot/sw.js");
    const listeners = {};
    const stored = new Map();
    const log = { put: 0, add: 0, addAll: [] };
    const cache = { addAll: async urls => { log.addAll.push(...urls); for (const u of urls) stored.set(u, true); }, put: async () => { log.put += 1; }, add: async () => { log.add += 1; } };
    const sandbox = {
        self: { location: { origin: "https://app.example" }, addEventListener: (type, fn) => { listeners[type] = fn; }, skipWaiting: () => {}, clients: { claim: async () => {} } },
        caches: { open: async () => cache, keys: async () => [], delete: async () => true, match: async key => (stored.has(key) ? { cached: key } : undefined) },
        fetch: async () => { throw new Error("offline"); },
        URL, Promise
    };
    vm.runInNewContext(source, sandbox);
    return { listeners, log, stored };
}

function fetchEvent(url, { method = "GET", mode = "cors" } = {}) {
    const event = { request: { url, method, mode }, handled: false, respondWith() { event.handled = true; }, waitUntil() {} };
    return event;
}

test("o service worker só guarda em cache a allowlist estática pública, uma vez, na instalação", async () => {
    const { listeners, log } = await loadServiceWorker();
    await new Promise(resolve => listeners.install({ waitUntil: promise => promise.then(resolve) }));
    assert.deepEqual(log.addAll.sort(), ["/app.css", "/design-tokens.css", "/offline.html", "/tokens.css"]);
    for (const path of log.addAll) assert.ok(!/api|vault|account|auth|admin/i.test(path), path);
});

test("o service worker nunca intercepta API, cofre, conta, administração, métodos não-GET nem outras origens", async () => {
    const { listeners, log } = await loadServiceWorker();
    await new Promise(resolve => listeners.install({ waitUntil: promise => promise.then(resolve) }));
    const untouched = [
        "https://app.example/api/vault/records", "https://app.example/api/account/session", "https://app.example/api/vault/documents/1",
        "https://app.example/admin", "https://app.example/api/admin/x", "https://app.example/dist/vault-page.js",
        "https://app.example/images/pocketvault-primary-blue.png", "https://outra.example/app.css"
    ];
    for (const url of untouched) {
        const event = fetchEvent(url);
        listeners.fetch(event);
        assert.equal(event.handled, false, url);
    }
    const post = fetchEvent("https://app.example/api/vault/records", { method: "POST" });
    listeners.fetch(post);
    assert.equal(post.handled, false);
    // Navegações (HTML autenticado) vão sempre à rede; o fallback é só a página offline estática.
    const nav = fetchEvent("https://app.example/vault", { mode: "navigate" });
    listeners.fetch(nav);
    assert.equal(nav.handled, true);
    assert.equal(log.put + log.add, 0, "nunca guarda respostas depois da instalação");
    const source = await read("wwwroot/sw.js");
    assert.ok(!/\.put\(|\.add\(/.test(source.replace(/\/\/.*$/gm, "")), "sem put()/add() no código");
});

test("sw.js e manifest são servidos pelo mesmo origin, sem cache indevido e com CSP worker/manifest 'self'", async () => {
    const headers = await read("Hosting/SecurityHeadersExtensions.cs");
    assert.match(headers, /manifest-src 'self'/);
    assert.match(headers, /worker-src 'self'/);
    assert.ok(!/'unsafe-(inline|eval)'/.test(headers));
});

function guardHarness({ unlocked = true, session = { authenticated: true } } = {}) {
    const doc = new EventTarget();
    doc.visibilityState = "visible";
    const win = new EventTarget();
    const calls = { autoLock: 0, lost: 0, reads: 0 };
    const state = { unlocked, session };
    const guard = createResumeGuard({
        doc, win,
        isUnlocked: () => state.unlocked,
        checkAutoLock: () => { calls.autoLock += 1; },
        readSession: async () => { calls.reads += 1; if (state.session instanceof Error) throw state.session; return state.session; },
        onSessionLost: () => { calls.lost += 1; state.unlocked = false; }
    });
    return { doc, win, calls, state, guard };
}
const tick = () => new Promise(resolve => setTimeout(resolve, 0));

test("ao voltar do segundo plano (visibilitychange/pageshow) julga o bloqueio e reconfirma a sessão", async () => {
    const h = guardHarness();
    h.doc.dispatchEvent(new Event("visibilitychange"));
    await tick();
    assert.equal(h.calls.autoLock, 1);
    assert.equal(h.calls.reads, 1);
    assert.equal(h.calls.lost, 0);
    const pageshow = new Event("pageshow"); pageshow.persisted = true;
    h.win.dispatchEvent(pageshow);
    await tick();
    assert.equal(h.calls.reads, 2);
});

test("sessão terminada ao voltar bloqueia o cofre; falha de rede e página escondida não mudam o estado", async () => {
    const lost = guardHarness({ session: { authenticated: false } });
    lost.doc.dispatchEvent(new Event("visibilitychange"));
    await tick();
    assert.equal(lost.calls.lost, 1);

    const offline = guardHarness({ session: new Error("offline") });
    offline.doc.dispatchEvent(new Event("visibilitychange"));
    await tick();
    assert.equal(offline.calls.lost, 0);

    const hidden = guardHarness();
    hidden.doc.visibilityState = "hidden";
    hidden.doc.dispatchEvent(new Event("visibilitychange"));
    await tick();
    assert.equal(hidden.calls.reads, 0);

    const locked = guardHarness({ unlocked: false });
    locked.doc.dispatchEvent(new Event("visibilitychange"));
    await tick();
    assert.equal(locked.calls.reads, 0);

    const disposed = guardHarness();
    disposed.guard.dispose();
    disposed.doc.dispatchEvent(new Event("visibilitychange"));
    await tick();
    assert.equal(disposed.calls.reads, 0);
});

import { setupInstall, isIosSafari, IOS_INSTRUCTIONS } from "../../src/PocketVault.Web/Client/ui/pwa-install.js";

function fakeWindow({ standalone = false, ua = "Mozilla/5.0 Chrome/130", platform = "Win32", touch = 0 } = {}) {
    const win = new EventTarget();
    win.matchMedia = () => ({ matches: standalone });
    win.navigator = { userAgent: ua, platform, maxTouchPoints: touch };
    return win;
}
function fakeButton() {
    const button = new EventTarget();
    button.hidden = true;
    button.addEventListener = EventTarget.prototype.addEventListener.bind(button);
    return button;
}
const IPHONE = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Version/18.0 Mobile/15E148 Safari/604.1";

test("instalação: o botão só aparece quando o browser oferece o evento e usa o prompt nativo", async () => {
    const win = fakeWindow();
    const button = fakeButton();
    setupInstall({ win, doc: {}, buttons: [button], hint: null });
    assert.equal(button.hidden, true);
    let prompted = 0;
    const event = new Event("beforeinstallprompt", { cancelable: true });
    event.prompt = async () => { prompted += 1; };
    event.userChoice = Promise.resolve({ outcome: "accepted" });
    win.dispatchEvent(event);
    assert.equal(event.defaultPrevented, true);
    assert.equal(button.hidden, false);
    button.dispatchEvent(new Event("click"));
    await tick();
    assert.equal(prompted, 1);
    assert.equal(button.hidden, true);
});

test("instalação: no Safari do iPhone mostra as instruções Partilhar → Adicionar ao ecrã principal; em modo instalado esconde tudo", () => {
    assert.ok(isIosSafari(fakeWindow({ ua: IPHONE, platform: "iPhone" })));
    assert.ok(!isIosSafari(fakeWindow({ ua: IPHONE.replace("Safari/604.1", "CriOS/130 Safari/604.1"), platform: "iPhone" })), "o Chrome do iOS não oferece este fluxo");
    const win = fakeWindow({ ua: IPHONE, platform: "iPhone" });
    const button = fakeButton();
    const hint = { hidden: true, textContent: "" };
    setupInstall({ win, doc: {}, buttons: [button], hint });
    assert.equal(button.hidden, false);
    button.dispatchEvent(new Event("click"));
    assert.equal(hint.textContent, IOS_INSTRUCTIONS);
    assert.equal(hint.hidden, false);
    const installed = fakeButton();
    installed.hidden = false;
    assert.equal(setupInstall({ win: fakeWindow({ standalone: true }), doc: {}, buttons: [installed], hint }).state, "installed");
    assert.equal(installed.hidden, true);
});
