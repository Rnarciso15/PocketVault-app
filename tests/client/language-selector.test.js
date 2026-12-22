// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { expandAccountPanels } from "./account-markup.js";
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

// Seletor de idioma PT | EN: o mesmo padrão no cofre Web, no site e no Centro de Ajuda (ordem fixa, bandeira ao lado
// do código, indicador elástico só com movimento permitido) e o idioma como primeiro passo do registo.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), "utf8");
const razor = read("src/PocketVault.Web/Components/Pages/Vault.razor");
const account = expandAccountPanels(read("src/PocketVault.Web/Components/Pages/Account.razor"));
const css = read("src/PocketVault.Web/wwwroot/css/access.css").replace(/\r\n/g, "\n");
const page = read("src/PocketVault.Web/Client/security/vault-page.js");

test("o idioma é o primeiro passo de «Criar conta», dentro do mesmo cartão, e já não há ecrã à parte", () => {
    assert.doesNotMatch(razor, /data-vault-language-gate|pv-langgate-title|Idioma · Language/);
    const register = razor.slice(razor.indexOf("data-vault-register hidden"));
    assert.ok(register.indexOf("data-vault-register-language") > 0, "o passo Idioma está dentro da secção do registo");
    assert.ok(register.indexOf("data-vault-register-language") < register.indexOf("data-vault-register-credentials"));
    assert.match(register, /<li data-vault-register-step data-state="todo" aria-current="step">Idioma<\/li>/);
    assert.match(register, /data-vault-lang="pt-PT"[\s\S]*data-vault-lang="en"/, "Português antes de English");
    assert.match(page, /REGISTER_STEPS = Object\.freeze\(\["register-language", "register-credentials", "register-totp", "register-email", "register-master", "register-photo"\]\)/);
    assert.match(page, /REGISTER_STEP_NAMES = Object\.freeze\(\["Idioma", "Conta", "Authenticator", "Email", "Password principal", "Fotografia"\]\)/);
});

test("o seletor da conta tem ordem fixa PT, EN, com a bandeira ao lado do código", () => {
    const group = account.slice(account.indexOf('class="pv-lang"'), account.indexOf("</div>", account.indexOf('class="pv-lang"')));
    const buttons = [...group.matchAll(/data-account-lang="([^"]+)"[^>]*><img[^>]*>(PT|EN)</g)].map(m => `${m[1]}:${m[2]}`);
    assert.deepEqual(buttons, ["pt-PT:PT", "en:EN"]);
});

test("o indicador elástico usa o token e só se move com movimento permitido", () => {
    const outside = css.replace(/@media \(prefers-reduced-motion: no-preference\) \{[\s\S]*?\n\}\n/, "");
    assert.doesNotMatch(outside, /\.pv-lang[^{]*\{[^}]*transition/, "sem transição fora do bloco no-preference");
    assert.match(css, /no-preference\) \{\s*\.pv-lang::before \{ transition: transform var\(--pv-motion-duration-slow\) var\(--pv-motion-easing-elastic\)/);
    assert.match(css, /\.pv-lang:has\(> :last-child:is\(\[aria-pressed="true"\], \[aria-current="page"\]\)\)::before \{ transform: translateX\(100%\)/);
});


test("«Recuperar a conta» segue o ecrã de entrada (pv-auth, pv-form, botão primário), com o seletor e o olho nas passwords", () => {
    const recovery = read("src/PocketVault.Web/Components/Pages/AccountPasswordRecovery.razor");
    assert.match(recovery, /class="pv-gate pv-auth"/);
    assert.match(recovery, /class="pv-auth__brand"/);
    assert.match(recovery, /class="pv-gate__title"/);
    assert.doesNotMatch(recovery, /Português \(Portugal\)|>English</, "o link solto deu lugar ao seletor");
    assert.match(recovery, /data-lang-link="en"/);
    assert.equal((recovery.match(/data-password-toggle=/g) ?? []).length, 2, "as duas passwords novas têm o olho");
    assert.match(read("src/PocketVault.Web/Client/entries/account.js"), /bindPasswordVisibility\(recoveryRoot\)/);
});

test("o olho da password não desaparece com o preenchimento automático do navegador", () => {
    const signin = read("src/PocketVault.Web/wwwroot/css/signin.css");
    assert.match(signin, /\.pv-field-input input:-webkit-autofill[\s\S]*box-shadow: inset 0 0 0 100vmax var\(--bg-app\)/);
    assert.match(signin, /\.pv-field-input \.pv-iconbutton \{[^}]*z-index: 1;/);
    assert.match(signin, /::-webkit-credentials-auto-fill-button/);
});

test("«Concluir a conta» segue o ecrã de entrada e tem o seletor de idioma", () => {
    const setup = read("src/PocketVault.Web/Components/Pages/AcademicSetup.razor");
    assert.match(setup, /class="pv-gate pv-auth"/);
    assert.match(setup, /class="pv-gate__title"/);
    assert.match(setup, /data-account-lang="pt-PT"[\s\S]*data-account-lang="en"/);
    assert.doesNotMatch(setup, /account-card|account-textlink/);
    assert.match(read("src/PocketVault.Web/Client/entries/account.js"), /bindLanguageButtons\(onboardingRoot/);
});

test("todos os botões de submissão da entrada e do registo mostram o mesmo estado de carregamento", () => {
    const razorSource = razor.slice(razor.indexOf('data-vault-signin'), razor.indexOf("data-vault-locked"));
    const submits = [...razorSource.matchAll(/<button type="submit"[^>]*>[\s\S]*?<\/button>/g)].map(m => m[0]);
    assert.ok(submits.length >= 6);
    const withoutSpinner = submits.filter(b => !b.includes("pv-spinner") && !b.includes("data-vault-passkey") && !b.includes("data-vault-local-create"));
    // «Continuar» da password principal é síncrono (só muda de passo): é o único sem spinner.
    assert.equal(withoutSpinner.length, 1, withoutSpinner.join("\n"));
    assert.match(page, /\[data-vault-signin\] button\[type=submit\]/);
    assert.match(page, /button\.setAttribute\("aria-busy", String\(on\)\)/);
    assert.match(page, /button\.disabled = on;/);
});

test("fotografia: o passo do registo explica o email por confirmar e a pré-visualização preenche o avatar", () => {
    assert.match(page, /error\?\.status === 403\) throw new Error\(t\("Confirma primeiro o email/);
    assert.match(page, /await finishRegistration\(\)/);
    assert.match(razor, /data-vault-register-photo[\s\S]*data-vault-photo-skip>Saltar</);
    const zone = read("src/PocketVault.Web/Client/ui/image-drop-zone.js");
    assert.match(zone, /previewCanvas \?\? canvas/);
    assert.match(zone, /showPreviewCanvas/);
    const accountPage = read("src/PocketVault.Web/Client/security/account-page.js");
    assert.match(accountPage, /previewCanvas: elements\.photoCanvas, showPreviewCanvas: false/);
    assert.doesNotMatch(accountPage + zone, /createObjectURL/, "sem URLs blob: (a CSP só permite img-src 'self')");
});
