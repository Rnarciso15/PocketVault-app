// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { createEmailConfirmationWatcher, isEmailConfirmed } from '../../src/PocketVault.Web/Client/security/email-confirmation-watcher.js';

// Relógio falso: o ciclo corre quando o teste o dispara.
function clock() {
    const timers = new Map(); let next = 1;
    return {
        schedule: fn => { const id = next++; timers.set(id, fn); return id; },
        clearSchedule: id => timers.delete(id),
        pending: () => timers.size,
        fire: async () => { const [id, fn] = [...timers][0]; timers.delete(id); fn(); await new Promise(r => setImmediate(r)); }
    };
}

test('confirmado quando o email ou a conta o dizem', () => {
    assert.equal(isEmailConfirmed({ emailConfirmed: true }), true);
    assert.equal(isEmailConfirmed({ active: true, emailConfirmed: false }), true);
    assert.equal(isEmailConfirmed({ active: false, emailConfirmed: false }), false);
    assert.equal(isEmailConfirmed(null), false);
});

test('o ciclo avança (Password principal) quando o email fica confirmado e depois para', async () => {
    const c = clock(); let confirmed = false; let reads = 0; let advanced = 0;
    const w = createEmailConfirmationWatcher({ readState: async () => { reads++; return { active: false, required: true, emailConfirmed: confirmed }; }, onConfirmed: () => advanced++, ...c });
    w.start();
    await c.fire(); assert.equal(reads, 1); assert.equal(advanced, 0); assert.equal(c.pending(), 1);
    confirmed = true;
    await c.fire(); assert.equal(advanced, 1); assert.equal(w.running, false); assert.equal(c.pending(), 0);
});

test('com a página escondida não pede ao servidor, mas continua a agendar', async () => {
    const c = clock(); let hidden = true; let reads = 0;
    const w = createEmailConfirmationWatcher({ readState: async () => { reads++; return { emailConfirmed: false }; }, onConfirmed() {}, isHidden: () => hidden, ...c });
    w.start();
    await c.fire(); assert.equal(reads, 0); assert.equal(c.pending(), 1);
    hidden = false; await c.fire(); assert.equal(reads, 1);
    w.stop(); assert.equal(c.pending(), 0);
});

test('checkNow (Já confirmei) verifica já e um 401 pára o ciclo', async () => {
    const c = clock(); const errors = [];
    let outcome = { emailConfirmed: true };
    const w = createEmailConfirmationWatcher({ readState: async () => { if (outcome instanceof Error) throw outcome; return outcome; }, onConfirmed() {}, onError: e => errors.push(e.status), ...c });
    w.start();
    outcome = Object.assign(new Error('x'), { status: 401 });
    assert.equal(await w.checkNow(), false);
    assert.deepEqual(errors, [401]); assert.equal(w.running, false);
});

test('um erro de rede não pára o ciclo; checkNow antes de start não faz nada', async () => {
    const c = clock(); let errors = 0;
    const w = createEmailConfirmationWatcher({ readState: async () => { throw new Error('net'); }, onConfirmed() {}, onError: () => errors++, ...c });
    assert.equal(await w.checkNow(), false); assert.equal(errors, 0);
    w.start(); await c.fire(); assert.equal(errors, 1); assert.equal(w.running, true); assert.equal(c.pending(), 1);
    w.stop();
});
