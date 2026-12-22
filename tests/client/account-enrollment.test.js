// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { expandAccountPanels } from "./account-markup.js";
import test from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createAccountSession } from "../../src/PocketVault.Web/Client/security/account-session.js";

const id = "11111111-2222-4333-8444-555555555555";
const enrollmentId = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
const rows = ["01", "10"];

function response(body, ok = true) {
    return { ok, status: ok ? 200 : 400, json: async () => body };
}

test("registration and TOTP challenge use same-origin antiforgery requests", async () => {
    const calls = [];
    const fetch = async (path, options = {}) => {
        calls.push({ path, options });
        if (path === "/api/auth/antiforgery") return response({ requestToken: "synthetic-csrf" });
        if (path === "/api/vault/initialize" && options.method !== "POST") return response({ vaultId: id, canInitialize: true });
        if (path === "/api/auth/register/begin") return response({ registrationId: id, enrollmentId, secret: "JBSWY3DPEHPK3PXP", uri: "otpauth://totp/PocketVault:Owner?secret=JBSWY3DPEHPK3PXP", qr: rows });
        if (path === "/api/auth/login/password") return response({ challengeId: enrollmentId });
        if (path === "/api/auth/passkey/register/begin" || path === "/api/auth/login/passkey/begin") return response({ challengeId: id, options: { challenge: "synthetic" } });
        return response(path === "/api/auth/recovery-codes" ? { codes: Array(8).fill("A".repeat(43)) }
            : path === "/api/auth/sessions/revoke-others" ? { revoked: 2 } : null,
            path === "/api/auth/register/confirm" || path === "/api/auth/login/totp" || path === "/api/auth/login/recovery"
            || path === "/api/auth/sessions/revoke-others" || path === "/api/auth/recovery-codes"
            || path.endsWith("/complete") || path === "/api/vault/initialize");
    };
    const account = createAccountSession({ fetch });

    const started = await account.beginRegistration("synthetic@example.test", "synthetic-account-password", "A", "", undefined, "Rita", "Sintética");
    assert.equal(started.registrationId, id);
    assert.equal(started.enrollmentId, enrollmentId);
    await account.confirmRegistration(id, enrollmentId, "123456");
    await account.beginRegistration("synthetic@example.test", "synthetic-account-password", "", "", true, "Rita", "Sintética");
    const openBody = JSON.parse(calls.filter(call => call.path === "/api/auth/register/begin").at(-1).options.body);
    assert.deepEqual(openBody, { email: "synthetic@example.test", password: "synthetic-account-password", academic: true, firstName: "Rita", lastName: "Sintética" });
    const challenge = await account.beginPasswordSignIn("synthetic@example.test", "synthetic-account-password");
    await account.completeTotpSignIn(challenge, "123456");
    await account.completeRecoverySignIn(challenge, "synthetic-recovery-code");
    await account.revokeOtherSessions();
    assert.equal((await account.issueRecoveryCodes("123456")).length, 8);
    const registration = await account.beginPasskeyRegistration();
    await account.completePasskeyRegistration(registration.challengeId, "{\"id\":\"synthetic\"}");
    const passkeyLogin = await account.beginPasskeySignIn();
    await account.completePasskeySignIn(passkeyLogin.challengeId, "{\"id\":\"synthetic\"}");
    assert.equal(await account.readInitialVaultId(), id);
    await account.initializeVaultHeader({
        formatVersion: 2, schemaVersion: 1, vaultId: new Uint8Array(16).fill(1), kdfAlgorithm: 1,
        kdfParameters: { memoryKiB: 262144, iterations: 3, parallelism: 4 }, salt: new Uint8Array(16).fill(2),
        vaultKeyId: new Uint8Array(16).fill(3), wrappedVaultKey: new Uint8Array(126).fill(4)
    });

    const mutations = calls.filter(call => call.options.method === "POST");
    assert.deepEqual(mutations.map(call => call.path), [
        "/api/auth/register/begin", "/api/auth/register/confirm", "/api/auth/register/begin", "/api/auth/login/password",
        "/api/auth/login/totp", "/api/auth/login/recovery", "/api/auth/sessions/revoke-others", "/api/auth/recovery-codes",
        "/api/auth/passkey/register/begin",
        "/api/auth/passkey/register/complete", "/api/auth/login/passkey/begin", "/api/auth/login/passkey/complete",
        "/api/vault/initialize"
    ]);
    for (const { options } of mutations) {
        assert.equal(options.credentials, "same-origin");
        assert.equal(options.cache, "no-store");
        assert.equal(options.headers.RequestVerificationToken, "synthetic-csrf");
        assert.equal(String(options.body ?? "").includes("master"), false);
    }
    const registrationBody = JSON.parse(mutations[0].options.body);
    assert.deepEqual(registrationBody, { email: "synthetic@example.test", password: "synthetic-account-password", bootstrapCode: "A", firstName: "Rita", lastName: "Sintética" });
    assert.deepEqual(JSON.parse(mutations[5].options.body), { challengeId: enrollmentId, code: "synthetic-recovery-code" });
    assert.deepEqual(JSON.parse(mutations[7].options.body), { totpCode: "123456" });
    const initCall = mutations.at(-1);
    const initBody = JSON.parse(initCall.options.body);
    assert.equal(initBody.vaultId, "AQEBAQEBAQEBAQEBAQEBAQ");
    assert.equal(initBody.wrappedVaultKey.length, 168);
    assert.equal(initCall.options.body.includes("synthetic-account-password"), false);
});

test("account sign-in request contains only the account credential, never a vault password field", async () => {
    const calls = [];
    const fetch = async (path, options = {}) => {
        calls.push({ path, options });
        if (path === "/api/auth/antiforgery") return response({ requestToken: "synthetic-csrf" });
        if (path === "/api/auth/login/password") return response({ challengeId: enrollmentId });
        return response(null, false);
    };
    const account = createAccountSession({ fetch });
    const accountPassword = "synthetic-account-password";
    const masterPassword = "synthetic-vault-master-password";

    await account.beginPasswordSignIn("synthetic@example.test", accountPassword);

    const request = calls.find(call => call.path === "/api/auth/login/password");
    assert.deepEqual(JSON.parse(request.options.body), {
        email: "synthetic@example.test",
        password: accountPassword
    });
    assert.equal(request.options.body.includes(masterPassword), false);
    assert.equal(Object.hasOwn(JSON.parse(request.options.body), "masterPassword"), false);
});

test("password TOTP sign-in reports a server lockout instead of an invalid code", async () => {
    const account = createAccountSession({
        fetch: async path => path === "/api/auth/antiforgery"
            ? response({ requestToken: "synthetic-csrf" })
            : { ok: false, status: 429, json: async () => null }
    });

    await assert.rejects(account.completeTotpSignIn(enrollmentId, "123456"), { name: "AccountLockedError" });
});

test("account password recovery API sends no master password and uses same-origin endpoints", async () => {
    const calls = [];
    const account = createAccountSession({ fetch: async (path, options = {}) => {
        calls.push({ path, options });
        if (path === "/api/auth/antiforgery") return response({ requestToken: "synthetic-csrf" });
        return response(null);
    } });

    await account.requestPasswordReset("synthetic@example.test", "en");
    await account.completePasswordReset("synthetic-reset-token", "Synthetic new account password 2026!");

    const mutations = calls.filter(call => call.options.method === "POST");
    assert.deepEqual(mutations.map(call => call.path), [
        "/api/auth/password-reset/request", "/api/auth/password-reset/complete"
    ]);
    assert.deepEqual(JSON.parse(mutations[0].options.body), { email: "synthetic@example.test", language: "en" });
    assert.deepEqual(JSON.parse(mutations[1].options.body), {
        token: "synthetic-reset-token", newPassword: "Synthetic new account password 2026!", language: "pt-PT"
    });
    assert.equal(mutations.some(call => Object.hasOwn(JSON.parse(call.options.body), "masterPassword")), false);
});

test("passkey registration reports when the server has no passkey configuration", async () => {
    const account = createAccountSession({
        fetch: async path => path === "/api/auth/antiforgery"
            ? response({ requestToken: "synthetic-csrf" })
            : { ok: false, status: 503, json: async () => null }
    });

    await assert.rejects(account.beginPasskeyRegistration(), { name: "PasskeyUnavailableError" });
});

test("vault initialization is refused unless the server confirms the vault is empty and writable", async () => {
    const account = createAccountSession({
        fetch: async path => path === "/api/vault/initialize"
            ? response({ vaultId: id, canInitialize: false })
            : response({ requestToken: "synthetic-csrf" })
    });

    await assert.rejects(account.readInitialVaultId(), /Request failed/);
});

test("Vault shows separate three-step forms and uses the PocketVault logo", async () => {
    const markup = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    assert.match(markup, /data-vault-register-credentials/);
    assert.match(markup, /data-vault-register-totp/);
    assert.match(markup, /data-vault-register-passkey/);
    assert.doesNotMatch(markup, /conta antiga|data-vault-legacy|data-vault-login-legacy/, "a atualização de conta antiga saiu da interface (ADR-0065)");
    assert.match(markup, /data-vault-upgrade-blocked/);
    assert.match(markup, /Esta conta precisa de ser atualizada\. Contacta o suporte\./);
    assert.match(markup, /src="\/images\/pocketvault-primary-blue\.png"/);
    assert.doesNotMatch(markup, /data-vault-bootstrap-secret/);
    assert.doesNotMatch(markup, /data-vault-register-bootstrap-code|data-vault-register-invite-code/);
    assert.match(markup, /data-vault-register-master-password-confirm/);
    assert.match(markup, /<li[^>]*>Password principal<\/li>/);
    assert.match(markup, /href="\/account\/password-recovery"[^>]*>Esqueceste-te da password\?/);
    assert.doesNotMatch(markup, /data-vault-checking|A verificar a sessão/);
    const coordinator = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.match(coordinator, /e\.locked\.hidden = loginRoute \|\| \(!\["checking", "signed-in"\]\.includes\(accountState\) \|\| state === "unlocked"\)/);
    assert.match(coordinator, /e\.password\.disabled = accountState !== "signed-in"/);
    assert.doesNotMatch(coordinator, /pendingLoginPassword/);
    assert.match(coordinator, /diferente da password da conta|têm de ser diferentes/);
    assert.match(coordinator, /master === pendingRegistrationAccountPassword/);
});

test("vault coordinator does not expose the removed bootstrap handler", async () => {
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    const publicApi = source.match(/return Object\.freeze\(\{([\s\S]*?)\n    \}\);/)?.[1];
    assert.ok(publicApi, "coordinator API should be present");
    assert.doesNotMatch(publicApi, /^\s*bootstrap\s*,/m);
});

test("account page offers TOTP verified recovery codes and other-session revocation", async () => {
    const markup = expandAccountPanels(await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Account.razor", import.meta.url), "utf8"));
    assert.match(markup, /data-account-recovery-generate/);
    assert.match(markup, /data-account-revoke-others/);
    assert.match(markup, /uso único/);
    const page = await readFile(new URL("../../src/PocketVault.Web/Client/security/account-page.js", import.meta.url), "utf8");
    assert.match(page, /elements\.recoveryList\.replaceChildren\(\.\.\.items\)/);
    assert.match(page, /data-account-revoke-others/);
});

test("registration failure offers the sign-in path for an already configured vault", async () => {
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.match(source, /Se o cofre já foi configurado, volta ao início de sessão/);
});
