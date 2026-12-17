// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import test from "node:test";
import { createAccountSession } from "../../src/PocketVault.Web/Client/security/account-session.js";

const reply = (body, ok = true, status = 200) => ({ ok, status, json: async () => body });
const recorder = (answer) => {
    const calls = [];
    const fetch = async (path, options = {}) => {
        calls.push({ path, options });
        return path === "/api/auth/antiforgery" ? reply({ requestToken: "synthetic-csrf" }) : answer(path, options);
    };
    return { calls, account: createAccountSession({ fetch }) };
};

test("sem fornecedores configurados (404) a lista é vazia e os fornecedores desconhecidos (incluindo a Apple) são ignorados", async () => {
    assert.deepEqual(await createAccountSession({ fetch: async () => reply(null, false, 404) }).listExternalProviders(), []);
    const { account } = recorder(() => reply([{ provider: "google", linked: true }, { provider: "evil", linked: false }, { provider: "apple", linked: true }]));
    const list = await account.listExternalProviders();
    assert.deepEqual(list.map(item => [item.provider, item.linked]), [["google", true]]);
});

test("a entrada só segue para os endereços https conhecidos do Google", async () => {
    for (const [url, accepted] of [
        ["https://accounts.google.com/o/oauth2/v2/auth?x=1", true],
        ["https://appleid.apple.com/auth/authorize?x=1", false],
        ["http://accounts.google.com/o/oauth2/v2/auth", false],
        ["https://accounts.google.com.evil.example/auth", false],
        ["https://evil.example/", false],
        ["javascript:alert(1)", false]
    ]) {
        const { account } = recorder(() => reply({ url }));
        if (accepted) assert.equal(await account.startExternal("google", "signin"), new URL(url).href);
        else await assert.rejects(account.startExternal("google", "signin"), undefined, url);
    }
});

test("ligar envia o código do Authenticator com antiforgery; entrar não envia código", async () => {
    const { calls, account } = recorder(() => reply({ url: "https://accounts.google.com/o/oauth2/v2/auth" }));
    await account.startExternal("google", "signin");
    await account.startExternal("google", "link", " 123456 ");
    const [signin, link] = calls.filter(call => call.path === "/api/auth/external/google/start");
    assert.equal(signin.options.headers.RequestVerificationToken, "synthetic-csrf");
    assert.deepEqual(JSON.parse(signin.options.body), { purpose: "signin" });
    assert.deepEqual(JSON.parse(link.options.body), { purpose: "link", currentTotpCode: "123456" });
});

test("fornecedor ou finalidade inválidos nunca chegam à rede", async () => {
    const { calls, account } = recorder(() => reply({}));
    await assert.rejects(account.startExternal("../x", "signin"));
    await assert.rejects(account.startExternal("google", "admin"));
    await assert.rejects(account.unlinkExternal("evil", "123456"));
    assert.equal(calls.length, 0);
});
