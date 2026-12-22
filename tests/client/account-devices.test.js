// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { expandAccountPanels } from "./account-markup.js";
import assert from "node:assert/strict";
import test from "node:test";
import { readFile } from "node:fs/promises";
import { createAccountSession } from "../../src/PocketVault.Web/Client/security/account-session.js";

const first = "11111111-2222-4333-8444-555555555555";
const second = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
const future = new Date(Date.now() + 86_400_000).toISOString();
const past = new Date(Date.now() - 86_400_000).toISOString();
const reply = (body, ok = true) => ({ ok, status: ok ? 200 : 400, json: async () => body });

test("only active Desktop installations are listed, with a validated shape", async () => {
    const fetch = async path => reply(path === "/api/auth/desktop/clients" ? [
        { clientId: first, displayName: "Portátil", createdUtc: past, expiresUtc: future, revokedUtc: null },
        { clientId: second, displayName: "Revogado", createdUtc: past, expiresUtc: future, revokedUtc: past },
        { clientId: "not-a-guid", displayName: "Inválido", expiresUtc: future, revokedUtc: null },
        { clientId: second, displayName: "Expirado", createdUtc: past, expiresUtc: past, revokedUtc: null }
    ] : null);
    const list = await createAccountSession({ fetch }).listDesktopClients();
    assert.deepEqual(list.map(item => item.displayName), ["Portátil"]);
});

test("removing an installation sends an antiforgery-protected DELETE for a valid id only", async () => {
    const calls = [];
    const fetch = async (path, options = {}) => {
        calls.push({ path, options });
        return reply(path === "/api/auth/antiforgery" ? { requestToken: "synthetic-csrf" } : null);
    };
    const account = createAccountSession({ fetch });
    await account.revokeDesktopClient(first);
    const call = calls.at(-1);
    assert.equal(call.path, `/api/auth/desktop/clients/${first}`);
    assert.equal(call.options.method, "DELETE");
    assert.equal(call.options.headers.RequestVerificationToken, "synthetic-csrf");
    await assert.rejects(account.revokeDesktopClient("../../x"));
    assert.equal(calls.length, 2);
});

test("the account page exposes the device list and the configured installation limit (never a literal)", async () => {
    const markup = expandAccountPanels(await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Account.razor", import.meta.url), "utf8"));
    assert.match(markup, /data-account-devices(?!-)/);
    assert.match(markup, /máximo @Beta\.MaxDesktopClientsPerAccount instalações Desktop/);
    assert.doesNotMatch(markup, /máximo \d+ instalações/);
});
