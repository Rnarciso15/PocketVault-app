// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import "./helpers/i18n.mjs";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import { SHORTCUT_COMMAND, createShortcutFill } from "../src/worker/shortcut-fill.js";

const ENTRY = { entryId: "123e4567-e89b-12d3-a456-426614174000", name: "Conta sintética", username: "ana", credentialHost: "example.com", requiresSubdomainConsent: false };

function setup({ context = { authenticated: true, unlocked: true, vaultId: "vault-a" }, matches = { state: "READY", entries: [ENTRY], pageHost: "example.com" }, fill = { state: "FILLED" }, openPopup = async () => {} } = {}) {
    const calls = [];
    const badge = [];
    const timers = [];
    const action = {
        setBadgeText: async ({ text }) => badge.push({ text }),
        setBadgeBackgroundColor: async ({ color }) => badge.push({ color }),
        setTitle: async ({ title }) => badge.push({ title })
    };
    const autofill = {
        listMatchingCredentials: async (...args) => { calls.push(["list", ...args]); return matches; },
        fillCredential: async (...args) => { calls.push(["fill", ...args]); return fill; }
    };
    const shortcut = createShortcutFill({ getContext: async () => context, autofill, action, openPopup: async () => { calls.push(["popup"]); return openPopup(); }, setTimer: (fn, ms) => { timers.push({ fn, ms }); return timers.length; } });
    return { shortcut, calls, badge, timers };
}

test("o comando é «fill-login»", () => { assert.equal(SHORTCUT_COMMAND, "fill-login"); });

test("uma só correspondência: preenche sem subdomínios e indica sucesso", async () => {
    const h = setup();
    assert.equal(await h.shortcut.run(), "FILLED");
    assert.deepEqual(h.calls, [["list", "vault-a", false], ["fill", "vault-a", ENTRY.entryId, false]]);
    assert.ok(h.badge.some(item => item.text === "✓"));
    assert.ok(h.timers.at(-1).ms >= 2000);
    h.timers.at(-1).fn();
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(h.badge.at(-1), { title: "PocketVault" });
});

test("sem correspondência: não preenche e diz que não há dados para este site", async () => {
    const h = setup({ matches: { state: "READY", entries: [], pageHost: "example.com" } });
    assert.equal(await h.shortcut.run(), "NO_MATCH");
    assert.equal(h.calls.some(call => call[0] === "fill"), false);
    assert.ok(h.badge.some(item => /example\.com/.test(item.title ?? "")));
});

test("várias correspondências: nunca adivinha, abre o popup para o utilizador escolher", async () => {
    const h = setup({ matches: { state: "READY", entries: [ENTRY, { ...ENTRY, entryId: "223e4567-e89b-12d3-a456-426614174000" }], pageHost: "example.com" } });
    assert.equal(await h.shortcut.run(), "MULTIPLE");
    assert.equal(h.calls.some(call => call[0] === "fill"), false);
    assert.deepEqual(h.calls.at(-1), ["popup"]);
});

test("várias correspondências sem openPopup disponível: indica o número no distintivo", async () => {
    const h = setup({ matches: { state: "READY", entries: [ENTRY, { ...ENTRY, entryId: "223e4567-e89b-12d3-a456-426614174000" }], pageHost: "example.com" }, openPopup: async () => { throw new Error("no gesture"); } });
    assert.equal(await h.shortcut.run(), "MULTIPLE");
    assert.ok(h.badge.some(item => item.text === "2"));
});

test("cofre bloqueado ou sessão terminada: nada é listado nem preenchido", async () => {
    for (const [context, outcome] of [[{ authenticated: false, unlocked: false, vaultId: null }, "SIGNED_OUT"], [{ authenticated: true, unlocked: false, vaultId: null }, "LOCKED"], [{ authenticated: true, unlocked: true, vaultId: null }, "FAILED"]]) {
        const h = setup({ context });
        assert.equal(await h.shortcut.run(), outcome);
        assert.deepEqual(h.calls, []);
        assert.ok(h.badge.some(item => item.text === (outcome === "FAILED" ? "×" : "!")));
    }
});

test("página sem suporte, estado obsoleto ou falha do preenchimento têm resultado próprio", async () => {
    assert.equal(await setup({ matches: { state: "UNSUPPORTED_PAGE", entries: [], pageHost: "" } }).shortcut.run(), "UNSUPPORTED");
    assert.equal(await setup({ matches: { state: "LOCKED", entries: [], pageHost: "" } }).shortcut.run(), "LOCKED");
    assert.equal(await setup({ fill: { state: "NO_LOGIN_FORM" } }).shortcut.run(), "NO_FORM");
    assert.equal(await setup({ fill: { state: "STALE" } }).shortcut.run(), "FAILED");
});

test("exceções e execuções simultâneas não deixam o atalho preso nem vazam texto", async () => {
    const throwing = setup();
    throwing.shortcut = createShortcutFill({ getContext: async () => { throw new Error("SYNTHETIC-SECRET-failure"); }, autofill: {}, action: { setBadgeText: async () => {}, setBadgeBackgroundColor: async () => {}, setTitle: async () => {} }, openPopup: async () => {}, setTimer: () => 0 });
    assert.equal(await throwing.shortcut.run(), "FAILED");
    let release;
    const slow = setup({ openPopup: async () => {} });
    slow.shortcut = createShortcutFill({ getContext: () => new Promise(resolve => { release = () => resolve({ authenticated: true, unlocked: true, vaultId: "vault-a" }); }),
        autofill: { listMatchingCredentials: async () => ({ state: "READY", entries: [ENTRY], pageHost: "example.com" }), fillCredential: async () => ({ state: "FILLED" }) },
        action: { setBadgeText: async () => {}, setBadgeBackgroundColor: async () => {}, setTitle: async () => {} }, openPopup: async () => {}, setTimer: () => 0 });
    const first = slow.shortcut.run();
    assert.equal(await slow.shortcut.run(), "BUSY");
    release();
    assert.equal(await first, "FILLED");
});

test("o manifesto declara o comando com atalho sugerido e descrição traduzida, sem permissões novas", async () => {
    const manifest = JSON.parse(await readFile(new URL("../manifest.json", import.meta.url), "utf8"));
    assert.equal(manifest.commands[SHORTCUT_COMMAND].description, "__MSG_commandFillLogin__");
    assert.match(manifest.commands[SHORTCUT_COMMAND].suggested_key.default, /^(Ctrl|Alt)\+Shift\+[A-Z]$/);
    assert.deepEqual(manifest.permissions, ["storage", "identity", "offscreen", "activeTab", "scripting"]);
});
