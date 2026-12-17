// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { INLINE_MENU_MESSAGE_TYPES, POPUP_MESSAGE_TYPES } from "../src/protocol/messages.js";
import { validateInlineMenuMessage, validatePopupMessage } from "../src/protocol/validate-message.js";
import { createWorkerMessageRouter } from "../src/worker/message-router.js";

const extensionId = "abcdefghijklmnopabcdefghijklmnop";
const runtime = { id: extensionId, getURL: path => `chrome-extension://${extensionId}/${path}` };
const menuSender = { id: extensionId, url: runtime.getURL("inline/menu.html"), tab: { id: 7 }, frameId: 3, documentId: "doc-menu" };
const popupSender = { id: extensionId, url: runtime.getURL("popup/index.html") };
const entryId = "123e4567-e89b-12d3-a456-426614174000";
let counter = 0;
const message = (type, extra = {}) => ({ protocolVersion: 1, requestId: `req_${++counter}`, type, ...extra });
const GENERATED = "Synthetic-Generated-1!";

test("ADR-0107: o menu inline só tem os tipos de leitura, preenchimento e entrega de password gerada", () => {
    assert.deepEqual([...INLINE_MENU_MESSAGE_TYPES], ["GET_STATUS", "GET_VAULT_STATUS", "LIST_VAULTS", "LIST_MATCHING_CREDENTIALS", "FILL_CREDENTIAL", "INLINE_FILL_PASSWORD"]);
    for (const type of ["VAULT_UNLOCK", "PREPARE_VAULT_UNLOCK", "COPY_CREDENTIAL_PASSWORD", "LOCK", "AUTH_LOGOUT", "AUTH_START", "SAVE_PROMPT_SET_ENABLED", "INLINE_ICON_SET_ENABLED"]) {
        assert.equal(INLINE_MENU_MESSAGE_TYPES.includes(type), false, type);
    }
});

test("MUTATION GUARD: o menu aceita os cinco pedidos e reconstrói só os campos permitidos", () => {
    assert.deepEqual(validateInlineMenuMessage(message("GET_STATUS"), menuSender, runtime), { protocolVersion: 1, requestId: `req_${counter}`, type: "GET_STATUS" });
    assert.ok(validateInlineMenuMessage(message("GET_VAULT_STATUS"), menuSender, runtime));
    assert.ok(validateInlineMenuMessage(message("LIST_VAULTS"), menuSender, runtime));
    const list = validateInlineMenuMessage(message("LIST_MATCHING_CREDENTIALS", { vaultId: "vault-a" }), menuSender, runtime);
    assert.equal(list.allowSubdomains, false);
    const fill = validateInlineMenuMessage(message("FILL_CREDENTIAL", { vaultId: "vault-a", entryId, allowSubdomains: true }), menuSender, runtime);
    assert.deepEqual([fill.type, fill.entryId, fill.allowSubdomains], ["FILL_CREDENTIAL", entryId, true]);
    assert.equal(validateInlineMenuMessage(message("FILL_CREDENTIAL", { vaultId: "vault-a", entryId: "nao-e-uuid" }), menuSender, runtime), null);
    assert.equal(validateInlineMenuMessage(message("GET_STATUS", { extra: 1 }), menuSender, runtime), null);
});

test("MUTATION GUARD: o menu nunca desbloqueia, copia, bloqueia nem escreve (mesmo com campos válidos)", () => {
    const forbidden = [
        message("VAULT_UNLOCK", { operationId: "a".repeat(20), password: "synthetic", generation: 0 }),
        message("PREPARE_VAULT_UNLOCK", { vaultId: "vault-a" }),
        message("CANCEL_PREPARED_UNLOCK", { operationId: "a".repeat(20), generation: 0 }),
        message("COPY_CREDENTIAL_PASSWORD", { vaultId: "vault-a", entryId }),
        message("LOCK", { generation: 0 }),
        message("AUTH_LOGOUT", { generation: 0 }),
        message("AUTH_START"),
        message("SELECT_VAULT_MODE", { mode: "WEB" }),
        message("SAVE_PROMPT_SET_ENABLED", { enabled: true }),
        message("SAVE_PROMPT_NEVER_REMOVE", { host: "example.com" }),
        message("INLINE_ICON_SET_ENABLED", { enabled: true }),
        message("INLINE_ICON_SETTINGS")
    ];
    for (const item of forbidden) assert.equal(validateInlineMenuMessage(item, menuSender, runtime), null, item.type);
});

test("MUTATION GUARD: só o iframe do menu (com separador e frame não-topo) é aceite", () => {
    const base = message("GET_STATUS");
    assert.ok(validateInlineMenuMessage(base, menuSender, runtime));
    for (const sender of [
        popupSender,
        { ...menuSender, tab: undefined },
        { ...menuSender, frameId: 0 },
        { ...menuSender, frameId: undefined },
        { ...menuSender, url: runtime.getURL("save-prompt/bar.html") },
        { ...menuSender, url: "https://evil.test/inline/menu.html" },
        { ...menuSender, url: `${menuSender.url}?x=1` },
        { ...menuSender, url: `${menuSender.url}#admin` },
        { ...menuSender, url: `${menuSender.url}#login?x=1` },
        { ...menuSender, id: "external" },
        { ...menuSender, tab: { id: "7" } },
        null
    ]) assert.equal(validateInlineMenuMessage(base, sender, runtime), null, JSON.stringify(sender));
    // O popup não passa a aceitar o remetente do menu nem os tipos novos do menu.
    assert.equal(validatePopupMessage(message("GET_STATUS"), menuSender, runtime), null);
    assert.equal(validatePopupMessage(message("INLINE_FILL_PASSWORD", { password: GENERATED }), popupSender, runtime), null);
    assert.equal(POPUP_MESSAGE_TYPES.includes("INLINE_FILL_PASSWORD"), false);
});

test("o fragmento #login e #register do URL do menu é aceite (o browser inclui-o em sender.url)", () => {
    for (const hash of ["#login", "#register"]) assert.ok(validateInlineMenuMessage(message("GET_STATUS"), { ...menuSender, url: `${menuSender.url}${hash}` }, runtime), hash);
});

test("a entrega da password gerada valida limites e campos", () => {
    assert.deepEqual(validateInlineMenuMessage(message("INLINE_FILL_PASSWORD", { password: GENERATED }), menuSender, runtime),
        { protocolVersion: 1, requestId: `req_${counter}`, type: "INLINE_FILL_PASSWORD", password: GENERATED });
    for (const password of ["curta", "x".repeat(65), 42, null, ["x".repeat(20)]]) {
        assert.equal(validateInlineMenuMessage(message("INLINE_FILL_PASSWORD", { password }), menuSender, runtime), null);
    }
    assert.equal(validateInlineMenuMessage(message("INLINE_FILL_PASSWORD", { password: GENERATED, vaultId: "v" }), menuSender, runtime), null);
});

test("popup: as definições do ícone validam o tipo do interruptor", () => {
    assert.ok(validatePopupMessage(message("INLINE_ICON_SETTINGS"), popupSender, runtime));
    assert.equal(validatePopupMessage(message("INLINE_ICON_SET_ENABLED", { enabled: "yes" }), popupSender, runtime), null);
    assert.equal(validatePopupMessage(message("INLINE_ICON_SET_ENABLED"), popupSender, runtime), null);
    assert.equal(validatePopupMessage(message("INLINE_ICON_SET_ENABLED", { enabled: true }), menuSender, runtime), null);
    assert.deepEqual(validatePopupMessage(message("INLINE_ICON_SET_ENABLED", { enabled: false }), popupSender, runtime).enabled, false);
});

function routerFor({ enabled = true, calls = [], binding = { kind: "login" } } = {}) {
    const handlers = new Proxy({}, { get: (_, type) => async (msg, source) => { calls.push({ type: msg.type, source }); return type === "GET_STATUS" ? { status: "AUTHENTICATED" } : type === "INLINE_FILL_PASSWORD" ? { state: "FILLED" } : { state: "READY", entries: [], pageHost: "example.com" }; } });
    return { calls, router: createWorkerMessageRouter({ runtime, handlers, isInlineMenuEnabled: async () => enabled, getMenuBinding: source => typeof binding === "function" ? binding(source) : binding }) };
}

test("ADR-0107: com o ícone desligado o worker recusa tudo o que vem do menu (também em separadores já abertos)", async () => {
    const { calls, router } = routerFor({ enabled: false });
    const response = await router(message("GET_STATUS"), menuSender);
    assert.equal(response.ok, false);
    assert.equal(calls.length, 0);
});

test("ADR-0107: com o ícone ligado o worker encaminha o pedido com a origem (separador) do menu e normaliza a resposta", async () => {
    const bindings = { kind: "login" };
    const { calls, router } = routerFor({ binding: () => bindings });
    const status = await router(message("GET_STATUS"), menuSender);
    assert.equal(status.ok, true);
    assert.equal(status.accountStatus, "AUTHENTICATED");
    const list = await router(message("LIST_MATCHING_CREDENTIALS", { vaultId: "vault-a" }), menuSender);
    assert.equal(list.state, "READY");
    assert.deepEqual(calls[1].source, { via: "inline-menu", tabId: 7, frameId: 3, documentId: "doc-menu" });
    bindings.kind = "register";
    const fill = await router(message("INLINE_FILL_PASSWORD", { password: GENERATED }), menuSender);
    assert.deepEqual([fill.ok, fill.state], [true, "FILLED"]);
    assert.equal("password" in fill, false, "a resposta nunca devolve a password");
    const rejected = await router(message("VAULT_UNLOCK", { operationId: "a".repeat(20), password: "synthetic", generation: 0 }), menuSender);
    assert.equal(rejected.ok, false);
    assert.equal(calls.some(call => call.type === "VAULT_UNLOCK"), false);
});

test("o popup continua a funcionar sem o menu e o pedido do popup leva a origem «popup»", async () => {
    const { calls, router } = routerFor({ enabled: false });
    const response = await router(message("GET_STATUS"), popupSender);
    assert.equal(response.ok, true);
    assert.deepEqual(calls[0].source, { via: "popup" });
});

test("GET_VAULT_STATUS devolve o vaultId só com o cofre desbloqueado e bem formado", async () => {
    const answer = result => createWorkerMessageRouter({ runtime, handlers: { GET_VAULT_STATUS: async () => result }, isInlineMenuEnabled: async () => true, getMenuBinding: () => ({ kind: "login" }) });
    const unlocked = await answer({ state: "UNLOCKED", generation: 1, vaultId: "vault-a" })(message("GET_VAULT_STATUS"), menuSender);
    assert.deepEqual([unlocked.vaultStatus, unlocked.vaultId], ["UNLOCKED", "vault-a"]);
    const locked = await answer({ state: "LOCKED", generation: 1, vaultId: "vault-a" })(message("GET_VAULT_STATUS"), menuSender);
    assert.equal("vaultId" in locked, false);
    const odd = await answer({ state: "UNLOCKED", generation: 1, vaultId: "../x y" })(message("GET_VAULT_STATUS"), menuSender);
    assert.equal("vaultId" in odd, false);
});

test("ADR-0107 M1: menu embutido pela página (sem associação) ou do tipo errado é recusado antes de chegar aos handlers", async () => {
    const unbound = routerFor({ binding: null });
    assert.equal((await unbound.router(message("GET_STATUS"), menuSender)).ok, false);
    assert.equal(unbound.calls.length, 0);
    const wrongKind = routerFor({ binding: { kind: "register" } });
    assert.equal((await wrongKind.router(message("LIST_MATCHING_CREDENTIALS", { vaultId: "vault-a" }), menuSender)).ok, false);
    const loginOnly = routerFor({ binding: { kind: "login" } });
    assert.equal((await loginOnly.router(message("INLINE_FILL_PASSWORD", { password: GENERATED }), menuSender)).ok, false);
    assert.equal(wrongKind.calls.length + loginOnly.calls.length, 0);
});
