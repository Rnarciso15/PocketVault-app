// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

// a entrada e a criação de conta seguem o protótipo com os tokens do design system.
const css = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/auth.css", import.meta.url), "utf8");
const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
const bare = css.replace(/\/\*[\s\S]*?\*\//g, "");

test("auth.css só usa tokens: sem cores literais, sem URLs de dados e sem @import (CSP)", () => {
    assert.doesNotMatch(bare, /#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(|\boklch\(/, "cores só em tokens.css");
    assert.doesNotMatch(bare, /url\(\s*["']?data:/i, "img-src 'self' recusa URLs de dados em máscaras e fundos");
    assert.doesNotMatch(bare, /@import|url\(\s*["']?https?:/i, "sem recursos externos");
});

test("auth.css trata o movimento reduzido, o ecrã estreito e o foco", () => {
    assert.match(css, /prefers-reduced-motion:\s*reduce/);
    assert.match(css, /@media \(max-width:\s*900px\)/);
    assert.match(css, /\.pv-auth \.pv-button\s*\{[^}]*min-height:\s*48px/);
    // Os campos de código de seis dígitos não perdem o seu estilo próprio (o input real fica transparente por cima das caixas).
    assert.match(css, /:not\(\[data-vault-code\],\s*\[data-vault-enroll-code\]\)/);
});

test("o campo de entrada tem limite de 3:1 (--border-control) e o erro não depende só da cor", () => {
    assert.match(css, /\.pv-auth \.pv-form input[^{]*\{[^}]*border-color:\s*var\(--border-control\)/);
    assert.match(css, /\.pv-auth \.pv-gate__error::before\s*\{[^}]*content:\s*"!"/, "o erro leva um sinal, não só a cor");
});

test("a entrada é um cartão com painel de marca e coluna do formulário", () => {
    const start = razor.lastIndexOf("<section", razor.indexOf("data-vault-signin hidden"));
    const signin = razor.slice(start, razor.indexOf("data-vault-upgrade-blocked"));
    assert.match(signin, /class="pv-gate pv-auth"/);
    assert.match(signin, /<aside class="pv-auth__brand"/);
    assert.match(signin, /<div class="pv-auth__main">/);
    assert.ok(signin.indexOf("pv-auth__brand") < signin.indexOf("pv-auth__main"), "a marca vem antes do formulário");
    assert.ok(signin.indexOf('data-vault-signin-title') > signin.indexOf("pv-auth__main"), "o título do passo vive na coluna do formulário");
    const brand = signin.slice(signin.indexOf("<aside"), signin.indexOf("</aside>"));
    assert.equal((brand.match(/<svg[^>]*aria-hidden="true"/g) ?? []).length, 3, "três ícones decorativos, escondidos dos leitores de ecrã");
    assert.doesNotMatch(brand, /\sstyle=/);
});

test("o painel de marca só promete o que existe", () => {
    const brand = razor.slice(razor.indexOf('<aside class="pv-auth__brand"'), razor.indexOf("</aside>"));
    assert.doesNotMatch(brand, /Google|SSO|zero-knowledge|conhecimento zero/i, "Google e SSO são das Fases 3 e 4; o servidor vê a password da conta (ADR-0055/0056)");
    assert.match(brand, /cifrado neste browser com a palavra-passe principal/i);
    assert.doesNotMatch(brand, /nunca (sai|é enviada)|não a conhece/i, "ADR-0064 §5: a password da conta chega ao servidor e pode ser reutilizada; sem garantias absolutas");
});

test("o passo da palavra-passe principal explica porquê duas palavras-passe", () => {
    const master = razor.slice(razor.indexOf("data-vault-register-master hidden"), razor.indexOf("data-vault-register-passkey"));
    assert.match(master, /<details class="pv-disclosure pv-why">/);
    assert.match(master, /Porque preciso de duas palavras-passe\?/);
    assert.match(master, /class="pv-auth-note"/);
});

test("a chave manual do Authenticator fica em bloco, por baixo do rótulo (Fase 1.5)", () => {
    // Em linha, o padding de .totp-secret (account.css) cobria «Chave manual:» e partia o código a meio de um grupo.
    assert.match(css, /\.pv-auth \[data-vault-totp-secret\]\s*\{[^}]*display:\s*block/);
});

test("«Abrir no Authenticator» tem um alvo de pelo menos 44 px (Fase 1.5)", () => {
    assert.match(css, /\.pv-auth \.totp-link\s*\{[^}]*min-height:\s*44px/);
});

test("o campo de utilizador para gestores de passwords existe no passo da password e fica fora do ecrã (Fase 1.5)", () => {
    const password = razor.slice(razor.indexOf("data-vault-login-password"), razor.indexOf("data-vault-login-totp"));
    const hint = password.match(/<input[^>]*data-vault-account-username-hint[^>]*>/)?.[0] ?? "";
    for (const attribute of ['autocomplete="username"', 'aria-hidden="true"', 'tabindex="-1"', "readonly"]) assert.ok(hint.includes(attribute), attribute);
    assert.match(css, /\.pv-auth \.pv-username-hint\s*\{[^}]*position:\s*absolute/);
});
