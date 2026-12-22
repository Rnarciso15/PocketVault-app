// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { expandAccountPanels } from "./account-markup.js";
import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createAccountDeletionPanel, DELETE_ACCOUNT_PHRASE } from "../../src/PocketVault.Web/Client/security/account-deletion.js";
import { createAccountSession } from "../../src/PocketVault.Web/Client/security/account-session.js";

function element(initial = {}) {
    const listeners = new Map();
    return Object.assign({
        value: "", hidden: false, disabled: false, textContent: "", dataset: {}, attributes: new Map(), focused: 0,
        setAttribute(name, value) { this.attributes.set(name, String(value)); },
        focus() { this.focused += 1; root.focusOrder.push(this.name); },
        addEventListener(type, handler) { listeners.set(type, handler); },
        removeEventListener(type) { listeners.delete(type); },
        click() { return listeners.get("click")?.(); },
        listeners
    }, initial);
}

const root = { focusOrder: [] };

function build() {
    root.focusOrder = [];
    const parts = {
        "[data-account-delete]": element({ name: "panel" }),
        "[data-account-delete-open]": element({ name: "open" }),
        "[data-account-delete-form]": element({ name: "form", hidden: true }),
        "[data-account-delete-password]": element({ name: "password" }),
        "[data-account-delete-totp]": element({ name: "totp" }),
        "[data-account-delete-recovery]": element({ name: "recovery" }),
        "[data-account-delete-phrase]": element({ name: "phrase" }),
        "[data-account-delete-submit]": element({ name: "submit" }),
        "[data-account-delete-cancel]": element({ name: "cancel" }),
        "[data-account-delete-status]": element({ name: "status" })
    };
    root.querySelector = selector => parts[selector] ?? null;
    return parts;
}

function fill(parts, { password = "Synthetic account password", totp = "123456", recovery = "", phrase = DELETE_ACCOUNT_PHRASE } = {}) {
    parts["[data-account-delete-password]"].value = password;
    parts["[data-account-delete-totp]"].value = totp;
    parts["[data-account-delete-recovery]"].value = recovery;
    parts["[data-account-delete-phrase]"].value = phrase;
}

const fieldsEmpty = parts => ["password", "totp", "recovery", "phrase"].every(name => parts[`[data-account-delete-${name}]`].value === "");

test("the panel starts closed, opens on demand with focus on the password and cancels without changing anything", async () => {
    const parts = build();
    let calls = 0;
    const panel = createAccountDeletionPanel(root, { account: { deleteAccount: async () => { calls += 1; } } });
    assert.equal(parts["[data-account-delete]"].dataset.deleteState, "idle");
    assert.equal(parts["[data-account-delete-form]"].hidden, true);
    assert.equal(parts["[data-account-delete-open]"].attributes.get("aria-expanded"), "false");

    panel.open();
    assert.equal(parts["[data-account-delete]"].dataset.deleteState, "confirming");
    assert.equal(parts["[data-account-delete-form]"].hidden, false);
    assert.equal(parts["[data-account-delete-open]"].attributes.get("aria-expanded"), "true");
    assert.deepEqual(root.focusOrder, ["password"]);

    fill(parts);
    panel.cancel();
    assert.equal(parts["[data-account-delete]"].dataset.deleteState, "idle");
    assert.equal(parts["[data-account-delete-form]"].hidden, true);
    assert.equal(fieldsEmpty(parts), true);
    assert.match(parts["[data-account-delete-status]"].textContent, /cancelada/);
    assert.deepEqual(root.focusOrder, ["password", "open"]);
    assert.equal(calls, 0);
});

test("nothing is sent until the password, exactly one factor and the typed phrase are present", async () => {
    const parts = build();
    const sent = [];
    const panel = createAccountDeletionPanel(root, { account: { deleteAccount: async body => { sent.push(body); } } });
    panel.open();

    fill(parts, { password: "" });
    await panel.submit();
    assert.match(parts["[data-account-delete-status]"].textContent, /password/);

    fill(parts, { totp: "", recovery: "" });
    await panel.submit();
    assert.match(parts["[data-account-delete-status]"].textContent, /Authenticator/);

    fill(parts, { totp: "123456", recovery: "r".repeat(43) });
    await panel.submit();
    assert.match(parts["[data-account-delete-status]"].textContent, /não os dois/);

    fill(parts, { phrase: "eliminar conta" });
    await panel.submit();
    assert.match(parts["[data-account-delete-status]"].textContent, /frase/);
    assert.equal(root.focusOrder.at(-1), "phrase");
    assert.deepEqual(sent, []);
    assert.equal(parts["[data-account-delete]"].dataset.deleteState, "confirming");
});

test("a confirmed request carries the three proofs, wipes the fields before waiting and reports the deletion once", async () => {
    const parts = build();
    const sent = [];
    let release;
    let fieldsDuringRequest = null;
    let deleted = 0;
    const account = {
        deleteAccount: async body => {
            sent.push(body);
            fieldsDuringRequest = fieldsEmpty(parts);
            await new Promise(resolve => { release = resolve; });
        }
    };
    const panel = createAccountDeletionPanel(root, { account, onDeleted: () => { deleted += 1; } });
    panel.open();
    fill(parts, { phrase: "  eliminar a minha conta " });

    const pending = panel.submit();
    assert.equal(parts["[data-account-delete]"].dataset.deleteState, "working");
    assert.equal(panel.isBusy, true);
    assert.equal(parts["[data-account-delete-submit]"].disabled, true);
    assert.equal(parts["[data-account-delete-cancel]"].disabled, true);
    await panel.submit();
    panel.cancel();
    assert.equal(sent.length, 1);
    assert.equal(fieldsDuringRequest, true);
    release();
    await pending;

    assert.deepEqual(sent[0], { currentPassword: "Synthetic account password", totpCode: "123456", recoveryCode: null, confirmation: "  eliminar a minha conta " });
    assert.equal(deleted, 1);
    assert.equal(parts["[data-account-delete]"].dataset.deleteState, "done");
    assert.equal(panel.isBusy, false);
    assert.equal(fieldsEmpty(parts), true);
});

test("a recovery code can replace the authenticator code", async () => {
    const parts = build();
    const sent = [];
    const panel = createAccountDeletionPanel(root, { account: { deleteAccount: async body => { sent.push(body); } } });
    panel.open();
    fill(parts, { totp: "", recovery: "r".repeat(43) });
    await panel.submit();
    assert.equal(sent[0].totpCode, null);
    assert.equal(sent[0].recoveryCode, "r".repeat(43));
});

test("failures keep the account, explain what happened without echoing the server and return focus to the password", async () => {
    const cases = [[400, /Não foi possível confirmar/], [429, /Tentativas a mais/], [503, /Nada foi apagado/], [500, /Nada foi apagado/], [undefined, /Nada foi apagado/]];
    for (const [status, pattern] of cases) {
        const parts = build();
        let deleted = 0;
        const panel = createAccountDeletionPanel(root, {
            account: { deleteAccount: async () => { throw Object.assign(new Error("server said: secret detail"), { status }); } },
            onDeleted: () => { deleted += 1; }
        });
        panel.open();
        fill(parts);
        await panel.submit();
        assert.match(parts["[data-account-delete-status]"].textContent, pattern);
        assert.equal(parts["[data-account-delete-status]"].textContent.includes("secret detail"), false);
        assert.equal(parts["[data-account-delete]"].dataset.deleteState, "confirming");
        assert.equal(parts["[data-account-delete-form]"].hidden, false);
        assert.equal(root.focusOrder.at(-1), "password");
        assert.equal(fieldsEmpty(parts), true);
        assert.equal(panel.isBusy, false);
        assert.equal(deleted, 0);
    }
});

test("dispose removes the handlers and wipes the fields", () => {
    const parts = build();
    const panel = createAccountDeletionPanel(root, { account: { deleteAccount: async () => {} } });
    panel.open();
    fill(parts);
    panel.dispose();
    assert.equal(fieldsEmpty(parts), true);
    assert.equal(parts["[data-account-delete-submit]"].listeners.size, 0);
});

test("the session client posts to the delete route with antiforgery and exposes only the status on failure", async () => {
    const calls = [];
    const fetch = async (path, options = {}) => {
        calls.push({ path, options });
        if (path === "/api/auth/antiforgery") return { ok: true, status: 200, json: async () => ({ requestToken: "synthetic-csrf" }) };
        return { ok: calls.length < 4, status: calls.length < 4 ? 204 : 429, json: async () => ({ detail: "must not leak" }) };
    };
    const account = createAccountSession({ fetch });
    await account.deleteAccount({ currentPassword: "p", totpCode: "123456", recoveryCode: null, confirmation: DELETE_ACCOUNT_PHRASE });
    const post = calls.find(call => call.path === "/api/auth/account/delete");
    assert.equal(post.options.method, "POST");
    assert.equal(post.options.credentials, "same-origin");
    assert.equal(post.options.cache, "no-store");
    assert.equal(post.options.headers.RequestVerificationToken, "synthetic-csrf");
    assert.deepEqual(JSON.parse(post.options.body), { currentPassword: "p", totpCode: "123456", recoveryCode: null, confirmation: DELETE_ACCOUNT_PHRASE });

    await assert.rejects(() => account.deleteAccount({ currentPassword: "p", totpCode: "1", recoveryCode: null, confirmation: "x" }),
        error => error.status === 429 && !String(error.message).includes("leak"));
});

test("markup: labelled fields, group semantics, expanded state, autofill hints and no HTML sinks", async () => {
    const page = expandAccountPanels(await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Account.razor", import.meta.url), "utf8"));
    const section = page.slice(page.indexOf("data-account-delete data-delete-state"), page.indexOf("data-account-status"));
    for (const id of ["account-delete-password", "account-delete-totp", "account-delete-recovery", "account-delete-phrase"])
        assert.match(section, new RegExp(`<label for="${id}"`));
    assert.match(section, /role="group" aria-labelledby="account-delete-title" aria-describedby="account-delete-warning"/);
    assert.match(section, /aria-expanded="false" aria-controls="account-delete-form"/);
    assert.match(section, /autocomplete="current-password"/);
    assert.match(section, /autocomplete="one-time-code"/);
    assert.match(section, /role="alert" data-account-delete-status/);
    assert.match(section, /Não há recuperação/);
    assert.match(section, /backup/);
    assert.doesNotMatch(section, /subscri|reembolso|faturação|Pro Cloud/i, "sem referências comerciais");
    assert.match(section, /ELIMINAR A MINHA CONTA/);
    assert.equal(/onclick|style=|<script/i.test(section), false);

    for (const file of ["account-deletion.js", "account-page.js", "account-session.js"]) {
        const source = await readFile(new URL(`../../src/PocketVault.Web/Client/security/${file}`, import.meta.url), "utf8");
        assert.equal(/innerHTML|outerHTML|insertAdjacentHTML|document\.write|\beval\(|new Function/.test(source), false, file);
    }
    const coordinator = await readFile(new URL("../../src/PocketVault.Web/Client/security/account-page.js", import.meta.url), "utf8");
    assert.match(coordinator, /createAccountDeletionPanel\(root/);
});
