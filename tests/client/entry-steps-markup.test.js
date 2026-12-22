// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

test("o passo de passkey não promete configuração posterior indisponível", async () => {
    const page = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    const client = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.doesNotMatch(client, /Podes configurá-la mais tarde/);
    assert.match(page, /data-vault-passkey-skip>Continuar sem passkey/);
});

// um assunto por ecrã na entrada e no registo.
const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");

/** O texto de um elemento que começa na marca dada e acaba no fecho da mesma etiqueta (formulários e secções). */
function block(marker, tag) {
    const start = razor.indexOf(marker);
    assert.ok(start >= 0, `${marker} não encontrado em Vault.razor`);
    const open = razor.lastIndexOf(`<${tag}`, start);
    const end = razor.indexOf(`</${tag}>`, start);
    assert.ok(open >= 0 && end > start, `fecho de <${tag}> não encontrado para ${marker}`);
    return razor.slice(open, end + tag.length + 3);
}

test("entrar tem um formulário por passo: email, password da conta e código", () => {
    const email = block("data-vault-login-email", "form");
    const password = block("data-vault-login-password", "form");
    const code = block("data-vault-login-totp", "form");
    assert.match(email, /data-vault-account-email(?=[\s=>])/);
    assert.doesNotMatch(email, /data-vault-account-password/, "o email não vem com a password");
    assert.match(password, /data-vault-account-password(?=[\s=>])/);
    assert.match(password, /data-vault-account-email-echo/);
    assert.match(password, /data-vault-login-change-email/);
    assert.match(password, /<form[^>]*\shidden/, "só o primeiro passo está visível ao início");
    assert.match(code, /data-vault-code(?=[\s=>])/);
});

test("criar conta: a conta, o Authenticator e a password principal são passos separados", () => {
    const credentials = block("data-vault-register-credentials", "form");
    const totp = block("data-vault-register-totp", "form");
    const master = block("data-vault-register-master hidden", "form");
    assert.doesNotMatch(credentials, /register-master-password/, "a password principal já não é pedida no primeiro passo");
    assert.match(credentials, /data-vault-register-password(?=[\s=>])/);
    assert.match(master, /data-vault-register-master-password(?=[\s=>])/);
    assert.match(master, /data-vault-register-master-password-confirm/);
    assert.match(master, /autocomplete="new-password"/);
    assert.match(master, /Ninguém a recupera por ti/);
    assert.doesNotMatch(master, /nunca é enviada|não a conhece/i, "ADR-0064 §5: nenhuma garantia absoluta de não transmissão");
    // A passkey é opcional e já não é um passo numerado.
    assert.match(block("data-vault-register-passkey", "section"), /data-vault-passkey-skip/);
    assert.doesNotMatch(totp, /Passo \d de 3/, "os números dos passos estão só no indicador");
});

test("T9: o indicador de passos é uma lista ordenada com aria-current no passo atual", () => {
    const steps = block("data-vault-register-steps", "div");
    assert.match(steps, /<ol aria-label="Passos para criar a conta">/);
    const items = [...steps.matchAll(/<li ([^>]*)>([^<]*)<\/li>/g)];
    assert.deepEqual(items.map(item => item[2]), ["Idioma", "Conta", "Authenticator", "Email", "Password principal", "Fotografia"]);
    assert.match(items[0][1], /aria-current="step"/);
    assert.doesNotMatch(items[1][1] + items[2][1], /aria-current/);
    assert.match(steps, /data-vault-register-step-text>Passo 1 de 6 · Idioma</);
});

test("T29: o registo já não pede convite nem código de configuração", async () => {
    assert.doesNotMatch(razor, /register-invite|register-bootstrap|Código do convite|Código de configuração/);
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.doesNotMatch(source, /registerInviteCode|registerBootstrapCode|consumeInviteFragment|invite-fragment/);
});

test("T7: a passkey vem primeiro, escondida até haver suporte, e o email aceita o preenchimento por passkey", () => {
    // O bloco do primeiro passo tem um div dentro (a passkey): vai até ao formulário da password, que é o passo seguinte.
    const method = razor.slice(razor.indexOf("data-vault-login-method"), razor.indexOf("data-vault-login-password"));
    const passkeyAt = method.indexOf("data-vault-passkey-signin");
    const emailAt = method.indexOf("data-vault-account-email");
    assert.ok(passkeyAt > 0 && emailAt > passkeyAt, "o botão da passkey vem antes do email");
    assert.match(method, /<div[^>]*data-vault-login-passkey[^>]*\shidden/, "escondido até o script confirmar o suporte");
    assert.match(method, /autocomplete="username webauthn"/);
    assert.match(method, /data-vault-email-continue/);
});

test("o ecrã de entrada tem título que recebe foco e uma região de erro anunciada", () => {
    assert.match(razor, /<h1[^>]*data-vault-signin-title[^>]*tabindex="-1"/);
    assert.match(razor, /data-vault-signin-lead/);
    const error = razor.match(/<p[^>]*data-vault-signin-error[^>]*>/)?.[0] ?? "";
    assert.match(error, /role="alert"/);
    assert.match(error, /id="vault-signin-error"/);
    assert.match(error, /\shidden/);
});
