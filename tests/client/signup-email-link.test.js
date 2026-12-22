// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// A ligação de confirmação abre um separador novo: a página da conta diz onde continuar e o assistente não fica preso.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createAccountPageCoordinator } from '../../src/PocketVault.Web/Client/security/account-page.js';

const tick = async () => { for (let i = 0; i < 8; i++) await new Promise(resolve => setTimeout(resolve, 0)); };
const read = path => readFileSync(new URL(`../../src/PocketVault.Web/${path}`, import.meta.url), 'utf8').replace(/\r\n/g, '\n');

function element() {
    return { hidden: true, textContent: '', value: '', dataset: {}, listeners: {}, isConnected: true,
        addEventListener(type, fn) { this.listeners[type] = fn; }, removeEventListener() {},
        setAttribute() {}, removeAttribute() {}, replaceChildren() {}, focus() {}, querySelector: () => null, querySelectorAll: () => [] };
}

async function confirmFromLink(readInitialVaultId) {
    const found = new Map();
    const root = element();
    root.querySelector = selector => found.get(selector) ?? found.set(selector, element()).get(selector);
    let confirmed = false;
    const account = { readInitialVaultId, confirmEmail: async () => { confirmed = true; }, readSession: async () => true,
        readVaultSession: async () => ({ authenticated: false }) };
    const location = { hash: `#verify=${'a'.repeat(43)}`, pathname: '/account/recovery', search: '' };
    await createAccountPageCoordinator(root, { account, location, history: { replaceState() {} } }).refresh();
    await tick();
    assert.equal(confirmed, true);
    return found.get('[data-account-vault-pending]').hidden;
}

test('depois de confirmar o email sem cofre, a página diz onde continuar', async () => {
    assert.equal(await confirmFromLink(async () => '00000000-0000-4000-8000-000000000000'), false);
});

test('com o cofre já criado (409) não aparece nada', async () => {
    assert.equal(await confirmFromLink(async () => { throw Object.assign(new Error('x'), { status: 409 }); }), true);
});

test('o assistente sai do passo da password principal quando o cofre já foi criado noutro separador', () => {
    const page = read('Client/security/vault-page.js');
    assert.match(page, /async function leaveIfVaultExists\(\)/);
    assert.match(page, /await readVaultStatus\(\) !== "exists"/);
    assert.match(page, /doc\.addEventListener\?\.\("visibilitychange", \(\) => void leaveIfVaultExists\(\)\)/);
});
