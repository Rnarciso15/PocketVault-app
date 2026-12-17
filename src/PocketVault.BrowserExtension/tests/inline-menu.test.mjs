// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { MIN_DWELL_MS, MIN_VISIBLE_MS } from "../src/save-prompt/bar-model.js";
import { startInlineMenu } from "../src/inline/menu-controller.js";
import { fillResultMessage, parseKind, pickVaultId, viewForAccount, viewForCredentials, viewForVaultStatus } from "../src/inline/menu-model.js";

const IDS = ["menu", "menu-title", "menu-body", "menu-list", "menu-suggest", "menu-generated", "menu-status", "menu-use", "menu-another", "menu-close"];
const ENTRY = { entryId: "123e4567-e89b-12d3-a456-426614174000", name: "Conta sintética", username: "ana@example.test", credentialHost: "example.com", requiresSubdomainConsent: false };
const trusted = { isTrusted: true, preventDefault() {} };
const flush = () => new Promise(resolve => setImmediate(resolve));

function element(id) {
    return {
        id, hidden: true, disabled: false, textContent: "", children: [], attributes: {}, listeners: {}, className: "", type: "",
        addEventListener(type, listener) { this.listeners[type] = listener; },
        setAttribute(name, value) { this.attributes[name] = String(value); },
        append(...nodes) { this.children.push(...nodes); },
        replaceChildren() { this.children = []; },
        focus() { harnessFocus = this; },
        getBoundingClientRect: () => ({ height: 120.4 })
    };
}
let harnessFocus = null;

function harness({ kind = "login", responses = {}, visibility = true } = {}) {
    let clock = 0;
    const sent = [];
    const posted = [];
    const timers = [];
    const elements = Object.fromEntries(IDS.map(id => [id, element(id)]));
    const documentListeners = {};
    const observers = [];
    class Observer {
        constructor(callback, options) { this.callback = callback; this.trackVisibility = visibility && options.trackVisibility === true; observers.push(this); }
        observe() {}
        disconnect() {}
    }
    const entries = [];
    const document = {
        querySelector: selector => selector === "#menu-list .entry" ? entries[0] ?? null : elements[selector.slice(1)] ?? null,
        querySelectorAll: () => entries,
        createElement: () => element("created"),
        addEventListener(type, listener) { documentListeners[type] = listener; },
        documentElement: { scrollHeight: 120 }, activeElement: null
    };
    const defaults = {
        GET_STATUS: { ok: true, accountStatus: "AUTHENTICATED" },
        GET_VAULT_STATUS: { ok: true, vaultStatus: "UNLOCKED", vaultId: "vault-a" },
        LIST_VAULTS: { ok: true, vaults: [{ vaultId: "vault-a" }] },
        LIST_MATCHING_CREDENTIALS: { ok: true, state: "READY", pageHost: "example.com", entries: [ENTRY] },
        FILL_CREDENTIAL: { ok: true, state: "FILLED" },
        INLINE_FILL_PASSWORD: { ok: true, state: "FILLED" },
        INLINE_MENU_HELLO: { ok: true }
    };
    let counter = 0;
    const started = startInlineMenu({
        document, kind, nonce: "nonce-synthetic-0001", parentOrigin: "https://www.example.com", IntersectionObserverType: Observer,
        runtime: { sendMessage: async message => { sent.push(structuredClone(message)); const answer = { ...defaults, ...responses }[message.type]; return typeof answer === "function" ? answer(message) : answer; } },
        parent: { postMessage: (message, origin) => posted.push({ message, origin }) },
        generatePassword: ({ length }) => `Synthetic-Generated-${length}`,
        now: () => clock, setTimeout: (fn, ms) => { timers.push({ fn, ms }); return timers.length; }, randomId: () => `req-${++counter}`
    });
    return {
        started, elements, sent, posted, timers, documentListeners, entries,
        types: () => sent.map(message => message.type).filter(type => type !== "INLINE_MENU_HELLO"),
        show(isVisible = true) { observers[0]?.callback([{ isIntersecting: isVisible, isVisible, intersectionRatio: 1, boundingClientRect: { left: 0, top: 0, width: 320, height: 120 } }]); },
        point() { documentListeners.pointerover?.({ isTrusted: true, target: "menu" }); },
        engage() { this.show(); this.point(); clock += Math.max(MIN_VISIBLE_MS, MIN_DWELL_MS); },
        advance(ms) { clock += ms; },
        entryButton: () => entries[0] ?? null
    };
}
// Os botões das entradas são criados dinamicamente: recolher o que o controlador acrescentou à lista.
async function loaded(options) {
    const h = harness(options);
    await h.started;
    h.entries.splice(0, h.entries.length, ...h.elements["menu-list"].children.flatMap(item => item.children));
    return h;
}

test("o fragmento do URL só admite os tipos login e register", () => {
    assert.equal(parseKind("#login"), "login");
    assert.equal(parseKind("#register"), "register");
    for (const value of ["", "#", "#admin", "#login?x", "login", undefined, null]) assert.equal(parseKind(value), null);
});

test("cofre desbloqueado: lista as credenciais do site com nós de texto (nunca HTML) e sem pedir passwords", async () => {
    const h = await loaded();
    assert.deepEqual(h.types(), ["GET_STATUS", "GET_VAULT_STATUS", "LIST_MATCHING_CREDENTIALS"]);
    assert.deepEqual(h.sent.at(-1), { protocolVersion: 1, requestId: "req-4", type: "LIST_MATCHING_CREDENTIALS", vaultId: "vault-a", allowSubdomains: false });
    assert.equal(h.elements["menu-list"].hidden, false);
    assert.match(h.elements["menu-title"].textContent, /example\.com/);
    const [button] = h.entries;
    assert.equal(button.children[0].textContent, "Conta sintética");
    assert.equal(button.children[1].textContent, "ana@example.test");
    assert.match(button.attributes["aria-label"], /Conta sintética.*ana@example\.test/);
    assert.equal(JSON.stringify(h.sent).includes("password"), false);
});

test("cofre bloqueado: diz «Desbloqueia o PocketVault» e nunca pede a password mestra nem lista credenciais", async () => {
    const h = await loaded({ responses: { GET_VAULT_STATUS: { ok: true, vaultStatus: "LOCKED" } } });
    assert.equal(h.elements["menu-title"].textContent, "Desbloqueia o PocketVault");
    assert.match(h.elements["menu-body"].textContent, /nunca é pedida nesta página/);
    assert.equal(h.elements["menu-list"].hidden, true);
    assert.deepEqual(h.types(), ["GET_STATUS", "GET_VAULT_STATUS"]);
    assert.equal(h.sent.some(message => ["VAULT_UNLOCK", "PREPARE_VAULT_UNLOCK"].includes(message.type)), false);
});

test("sessão terminada ou resposta inválida: mensagem estável e nenhum pedido seguinte", async () => {
    const signedOut = await loaded({ responses: { GET_STATUS: { ok: true, accountStatus: "SIGNED_OUT" } } });
    assert.equal(signedOut.elements["menu-title"].textContent, "Entra no PocketVault");
    assert.deepEqual(signedOut.types(), ["GET_STATUS"]);
    const failed = await loaded({ responses: { GET_STATUS: { ok: false } } });
    assert.match(failed.elements["menu-body"].textContent, /Não foi possível obter/);
    const none = await loaded({ responses: { LIST_MATCHING_CREDENTIALS: { ok: true, state: "READY", pageHost: "example.com", entries: [] } } });
    assert.match(none.elements["menu-title"].textContent, /Sem dados de acesso/);
    const stale = await loaded({ responses: { LIST_MATCHING_CREDENTIALS: { ok: true, state: "STALE", entries: [], pageHost: "" } } });
    assert.match(stale.elements["menu-body"].textContent, /Não foi possível obter/);
});

test("sem vaultId no estado, usa o único cofre listado; com vários cofres não adivinha", async () => {
    const single = await loaded({ responses: { GET_VAULT_STATUS: { ok: true, vaultStatus: "UNLOCKED" } } });
    assert.deepEqual(single.types(), ["GET_STATUS", "GET_VAULT_STATUS", "LIST_VAULTS", "LIST_MATCHING_CREDENTIALS"]);
    const several = await loaded({ responses: { GET_VAULT_STATUS: { ok: true, vaultStatus: "UNLOCKED" }, LIST_VAULTS: { ok: true, vaults: [{ vaultId: "a" }, { vaultId: "b" }] } } });
    assert.deepEqual(several.types(), ["GET_STATUS", "GET_VAULT_STATUS", "LIST_VAULTS"]);
    assert.match(several.elements["menu-body"].textContent, /Não foi possível obter/);
});

test("MUTATION GUARD: cliques sintéticos nunca preenchem", async () => {
    const h = await loaded();
    h.engage();
    h.entries[0].listeners.click({ isTrusted: false, preventDefault() {} });
    h.documentListeners.keydown({ isTrusted: false, key: "Escape" });
    await flush();
    assert.equal(h.types().includes("FILL_CREDENTIAL"), false);
    assert.equal(h.posted.some(item => item.message.action === "close"), false);
});

test("MUTATION GUARD: preencher exige o menu visível sem oclusão e permanência mínima (clickjacking)", async () => {
    const h = await loaded();
    h.entries[0].listeners.click(trusted);
    h.show();
    h.advance(MIN_VISIBLE_MS - 1);
    h.entries[0].listeners.click(trusted);
    h.show(false);
    h.advance(MIN_VISIBLE_MS * 2);
    h.entries[0].listeners.click(trusted);
    await flush();
    assert.equal(h.types().includes("FILL_CREDENTIAL"), false, "sem visibilidade, ponteiro ou tempo mínimo não há ação");
    h.engage();
    h.entries[0].listeners.click(trusted);
    await flush();
    const fill = h.sent.find(message => message.type === "FILL_CREDENTIAL");
    assert.deepEqual([fill.vaultId, fill.entryId, fill.allowSubdomains], ["vault-a", ENTRY.entryId, false]);
    assert.deepEqual(h.posted.at(-1).message, { type: "pocketvault-inline-menu", action: "close" });
    assert.equal(h.posted.at(-1).origin, "https://www.example.com");
});

test("MUTATION GUARD: sem suporte de IntersectionObserver v2 o menu não preenche", async () => {
    const h = await loaded({ visibility: false });
    h.engage();
    h.entries[0].listeners.click(trusted);
    await flush();
    assert.equal(h.types().includes("FILL_CREDENTIAL"), false);
});

test("preenchimento recusado: mostra mensagem estável e o menu fica aberto; cofre bloqueado volta ao aviso", async () => {
    const failed = await loaded({ responses: { FILL_CREDENTIAL: { ok: true, state: "NO_LOGIN_FORM" } } });
    failed.engage();
    failed.entries[0].listeners.click(trusted);
    await flush();
    assert.match(failed.elements["menu-status"].textContent, /Não foi possível preencher/);
    assert.equal(failed.posted.some(item => item.message.action === "close"), false);
    const locked = await loaded({ responses: { FILL_CREDENTIAL: { ok: true, state: "LOCKED" } } });
    locked.engage();
    locked.entries[0].listeners.click(trusted);
    await flush();
    assert.equal(locked.elements["menu-title"].textContent, "Desbloqueia o PocketVault");
});

test("Escape fecha o menu e o menu expira sozinho", async () => {
    const h = await loaded();
    h.documentListeners.keydown({ isTrusted: true, key: "Escape" });
    assert.equal(h.posted.at(-1).message.action, "close");
    const timer = (await loaded()).timers.find(item => item.ms === 120_000);
    assert.ok(timer);
});

test("criação de conta: sugere uma password gerada localmente sem tocar no cofre e só a entrega com gate confiável", async () => {
    const h = await loaded({ kind: "register" });
    assert.deepEqual(h.types(), [], "nenhum pedido ao worker até o utilizador escolher");
    assert.equal(h.elements["menu-suggest"].hidden, false);
    assert.equal(h.elements["menu-generated"].textContent, "Synthetic-Generated-20");
    assert.match(h.elements["menu-body"].textContent, /Não fica guardada no PocketVault/);
    h.elements["menu-use"].listeners.click({ isTrusted: false, preventDefault() {} });
    h.elements["menu-use"].listeners.click(trusted);
    await flush();
    assert.deepEqual(h.types(), [], "sem gate não entrega");
    h.engage();
    h.elements["menu-use"].listeners.click(trusted);
    await flush();
    assert.deepEqual(h.sent.slice(1), [{ protocolVersion: 1, requestId: "req-2", type: "INLINE_FILL_PASSWORD", password: "Synthetic-Generated-20" }]);
    assert.equal(h.posted.at(-1).message.action, "close");
    assert.equal(h.elements["menu-generated"].textContent, "", "a sugestão é limpa ao fechar");
    assert.equal(JSON.stringify(h.posted).includes("Synthetic-Generated"), false, "a password nunca segue por postMessage para a página");
});

test("criação de conta: falha de entrega mostra aviso e «Gerar outra» é local", async () => {
    const h = await loaded({ kind: "register", responses: { INLINE_FILL_PASSWORD: { ok: true, state: "NO_FORM" } } });
    h.engage();
    h.elements["menu-use"].listeners.click(trusted);
    await flush();
    assert.match(h.elements["menu-status"].textContent, /Não foi possível preencher/);
    const before = h.sent.length;
    h.elements["menu-another"].listeners.click(trusted);
    assert.equal(h.sent.length, before);
});

test("funções puras: vistas do worker falham fechadas", () => {
    assert.equal(viewForAccount({ ok: true, accountStatus: "AUTHENTICATED" }), null);
    assert.equal(viewForAccount({ ok: true, accountStatus: "SIGNED_OUT" }).state, "SIGNED_OUT");
    assert.equal(viewForAccount(null).state, "ERROR");
    assert.equal(viewForVaultStatus({ ok: true, vaultStatus: "UNLOCKED" }), null);
    assert.equal(viewForVaultStatus({ ok: true, vaultStatus: "???" }).state, "LOCKED");
    assert.equal(viewForCredentials({ ok: true, state: "UNSUPPORTED_PAGE" }).state, "ERROR");
    assert.equal(viewForCredentials({ ok: true, state: "READY", entries: new Array(80).fill(ENTRY) }).entries.length, 50);
    assert.equal(pickVaultId({ vaultId: "x" }, null), "x");
    assert.equal(pickVaultId({}, { ok: true, vaults: [] }), null);
});

test("o HTML do menu usa só texto localizado, sem estilos nem scripts em linha", async () => {
    const html = await readFile(new URL("../src/inline/menu.html", import.meta.url), "utf8");
    assert.doesNotMatch(html, /\sstyle=|<style|onclick=|javascript:|<script(?![^>]*\ssrc=)/i);
    assert.match(html, /<script type="module" src="menu\.js"><\/script>/);
    assert.match(html, /role="dialog"/);
    const css = await readFile(new URL("../src/inline/menu.css", import.meta.url), "utf8");
    assert.match(css, /prefers-reduced-motion: reduce/);
    assert.match(css, /:focus-visible \{ outline: 3px solid var\(--pv-color-focus-ring\); outline-offset: 2px; \}/);
    for (const declaration of css.matchAll(/border-radius:\s*([^;]+);/g)) assert.match(declaration[1], /^(?:var\(--pv-radius-[a-z]+\)|50%|999px)$/);
});

test("ADR-0107 M1: o menu só arranca depois de o worker aceitar o nonce; sem isso não pede nem mostra nada à página", async () => {
    const h = harness({ responses: { INLINE_MENU_HELLO: { ok: false } } });
    await h.started;
    assert.deepEqual(h.sent.map(message => message.type), ["INLINE_MENU_HELLO"]);
    assert.equal(h.sent[0].nonce, "nonce-synthetic-0001");
    assert.deepEqual(h.posted, []);
    assert.equal(h.timers.length, 0);
});


test("duas etapas: depois do utilizador o menu fica aberto com a indicação do passo seguinte e fecha por si", async () => {
    const h = await loaded({ responses: { FILL_CREDENTIAL: { ok: true, state: "FILLED", step: "USERNAME" } } });
    h.engage();
    h.entries[0].listeners.click(trusted);
    await flush();
    assert.equal(h.posted.some(item => item.message.action === "close"), false);
    assert.match(h.elements["menu-status"].textContent, /utilizador preenchido/i);
    const closer = h.timers.at(-1);
    assert.ok(closer.ms >= 2000 && closer.ms <= 6000);
    closer.fn();
    assert.deepEqual(h.posted.at(-1).message, { type: "pocketvault-inline-menu", action: "close" });
});

test("mensagens de preenchimento por etapa", () => {
    assert.match(fillResultMessage("FILLED", "USERNAME"), /utilizador preenchido/i);
    assert.match(fillResultMessage("FILLED", "PASSWORD"), /password preenchida/i);
    assert.equal(fillResultMessage("FILLED", "FULL"), fillResultMessage("FILLED"));
    assert.equal(fillResultMessage("FILLED", "invalid"), fillResultMessage("FILLED"));
});
