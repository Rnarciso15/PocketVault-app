// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { passwordStrength } from '../../src/PocketVault.Web/Client/security/password-strength.js';
import { createAccountSession } from '../../src/PocketVault.Web/Client/security/account-session.js';

const read = path => readFileSync(new URL(`../../src/PocketVault.Web/${path}`, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const page = read('Client/security/vault-page.js');

test('a força da password é só orientação: vazia não mostra nada, curta é fraca, longa e variada é forte', () => {
    assert.deepEqual(passwordStrength(''), { level: 0, label: '' });
    assert.equal(passwordStrength('abc').level, 1);
    assert.equal(passwordStrength('aaaaaaaaaaaaaaaaaaaaaaaa').level, 1);
    assert.equal(passwordStrength("correto cavalo bateria").level >= 2, true);
    assert.equal(passwordStrength('Ab1!Ab1!Ab1!Zq9?Mn4#Xy7').level, 4);
    assert.equal(passwordStrength(undefined).level, 0);
});

test('readInitialVaultId expõe o estado HTTP para distinguir «já existe» (409) de uma recusa', async () => {
    const account = createAccountSession({ fetch: async () => ({ ok: false, status: 409, json: async () => ({}) }) });
    await assert.rejects(account.readInitialVaultId(), error => error.status === 409);
});

test('conta autenticada sem cofre: o estado do cofre decide entre criar e desbloquear, nunca só um erro genérico', () => {
    assert.match(page, /async function readVaultStatus\(\)/);
    assert.match(page, /error\?\.status === 409\) return "exists"/);
    assert.match(page, /return isSnapshotMissing\(error\) \? "missing" : "unknown"/);
    assert.match(page, /async function serverSaysVaultMissing\(\) \{\s*return await readVaultStatus\(\) === "missing";/);
    // conta com cofre: continua no desbloqueio (o ecrã de criação só aparece com vaultSetupRequired)
    assert.match(page, /const setupGate = vaultSetupRequired && !localMode && accountState === "signed-in"/);
    assert.match(page, /\|\| setupGate;/);
});

test('desbloquear um cofre que não existe leva ao passo de criar a password principal, sem «Não foi possível desbloquear»', () => {
    assert.match(page, /else if \(!headerRead && !initializeIfMissing && !localMode && !demoMode && isSnapshotMissing\(error\)\) \{[^}]*locked\("", true\);\s*vaultSetupRequired = true;\s*pane\(\);\s*e\.localCreatePassword\.focus\?\.\(\);/);
});

test('criar a password principal: confirmação, aviso sem recuperação, força e botão com loading', () => {
    const razor = read('Components/Pages/Vault.razor');
    assert.match(page, /title: "Cria a password principal do cofre"/);
    assert.match(page, /Não há recuperação: sem ela, ninguém consegue abrir o cofre/);
    assert.match(razor, /data-vault-local-create-confirm/);
    assert.match(razor, /data-vault-local-create-strength role="status"/);
    assert.match(razor, /data-vault-loss-ack required/);
    assert.match(page, /setButtonBusy\(e\.localCreateButton, true, t\("A criar o cofre…"\)\)/);
    assert.match(page, /setButtonBusy\(e\.localCreateButton, false\)/);
    // o código de criar o cofre é o existente (mesma função, mesmo formato): nada de criptografia nova
    assert.match(page, /buildInitialVaultHeader\(password, vaultIdentifierBytes\)/);
});

test('email por confirmar: «Concluir a conta» continua para a criação da password principal', () => {
    const setup = read('Components/Pages/AcademicSetup.razor');
    assert.match(setup, /data-onboarding-continue href="\/vault"/);
    // o assistente público já não sai desta página; /account/setup fica só como rede de segurança (sem o passo no markup)
    assert.match(page, /root\.dataset\.academicPublicRegistration === "true" && e\.registerVerify/);
});

test('assistente único: no registo público o Authenticator leva ao passo Email, sem sair para /account/setup', () => {
    const confirm = page.slice(page.indexOf('async function confirmEnrollment'), page.indexOf('function showEmailStep') > 0 ? page.indexOf('function showEmailStep') : undefined);
    const branch = confirm.slice(confirm.indexOf('academicPublicRegistration === "true" && e.registerVerify'));
    const publicBranch = branch.slice(0, branch.indexOf('return;'));
    assert.match(publicBranch, /setSigninStep\("register-email"\)/);
    assert.match(publicBranch, /accountState = "passkey-setup"/);
    assert.doesNotMatch(publicBranch, /location\.assign/);
    // a password da conta continua em memória (só se compara no passo da password principal)
    assert.doesNotMatch(publicBranch, /pendingRegistrationAccountPassword = null/);
    const razor = read('Components/Pages/Vault.razor');
    assert.match(razor, /data-vault-register-verify[\s\S]*data-vault-verify-check[^>]*>Já confirmei</);
    assert.match(razor, /data-vault-verify-resend[^>]*>Reenviar email de confirmação</);
    assert.ok(razor.indexOf('data-vault-register-verify') < razor.indexOf('data-vault-register-master hidden'), 'Email vem antes da password principal');
});

test('password principal: apaga a password da conta, não pede passkey no registo público e abre o cofre com a função existente', () => {
    const submit = page.slice(page.indexOf('function submitRegistrationMaster'), page.indexOf('async function signInWithCode'));
    assert.ok(submit.indexOf('pendingRegistrationAccountPassword = null') > submit.indexOf('master === pendingRegistrationAccountPassword'));
    assert.match(submit, /academicPublicRegistration === "true"\) \{ void finishPasskeyStep\(\); return; \}/);
    assert.match(page, /createInitialVaultHeader\(password, vaultIdentifierBytes\)|buildInitialVaultHeader\(password, vaultIdentifierBytes\)/);
    assert.match(page, /await unlockWithPassword\(password, true\)/);
    // abandonar ou bloquear apaga também a password da conta e para a verificação
    assert.match(page, /pendingRegistrationAccountPassword = null;\s*pendingRegistrationEmail = null;\s*emailWatcher\.stop\(\);/);
});

test('o passo Email traduz-se e o indicador tem seis passos', () => {
    assert.match(page, /const REGISTER_STEPS = Object\.freeze\(\["register-language", "register-credentials", "register-totp", "register-email", "register-master", "register-photo"\]\)/);
    assert.match(page, /"Idioma", "Conta", "Authenticator", "Email", "Password principal", "Fotografia"/);
    const en = read('Client/i18n/en.js');
    for (const key of ['Confirma o email', 'Já confirmei', 'A reenviar…', 'Enviámos uma ligação de confirmação para {email}.']) assert.ok(en.includes(`"${key}"`), key);
});

test("ao abrir o cofre a partir de /criar-conta ou /entrar, o URL e o título mudam juntos", () => {
    const source = read("Client/security/vault-page.js");
    const helper = source.slice(source.indexOf("function openVaultRoute()"), source.indexOf("function isSignInRoute()"));
    assert.ok(helper.includes("replaceState"));
    assert.ok(helper.includes("doc.title = \"Cofre | PocketVault\""));
    assert.equal((source.match(/openVaultRoute\(\);/g) ?? []).length, 3);
    assert.equal((source.match(/replaceState\?\.\(\{\}, \"\", \"\/vault\"\)/g) ?? []).length, 1);
});
