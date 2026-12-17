// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from 'node:assert/strict';
import test from 'node:test';
import { createVaultDialogs } from '../../src/PocketVault.Web/Client/ui/vault-dialogs.js';
function fixture() {
    const nodes = [];
    const doc = { activeElement: { isConnected: true, focus() { doc.restored = true; } } };
    doc.createElement = tag => {
        const node = new EventTarget();
        Object.assign(node, { tag, children: [], value: '', textContent: '',
            setAttribute(name, value) { this[name] = value; },
            append(...items) { this.children.push(...items); },
            replaceChildren() { this.children = []; },
            showModal() { this.open = true; }, close() { this.open = false; },
            remove() { this.removed = true; }, focus() { doc.activeElement = this; }, select() { this.selected = true; } });
        nodes.push(node); return node;
    };
    doc.body = doc.createElement('body');
    return { doc, nodes, dialogs: createVaultDialogs(doc), find: tag => nodes.find(n => n.tag === tag) };
}
const event = type => new Event(type, { cancelable: true });
test('delete defaults to cancel, submits explicitly and restores focus', async () => {
    const f = fixture(); const result = f.dialogs.confirm('Apagar entrada sintética?');
    assert.equal(f.doc.activeElement.textContent, 'Cancelar');
    f.find('form').dispatchEvent(event('submit'));
    assert.equal(await result, true); assert.equal(f.doc.restored, true);
    assert.equal(f.find('dialog').removed, true); assert.equal(f.find('p').textContent, '');
});
test('rename selects current name, rejects blank and trims accepted text', async () => {
    const f = fixture(); const result = f.dialogs.prompt('Pasta sintética', 'Trabalho');
    const input = f.find('input'); assert.equal(f.doc.activeElement, input); assert.equal(input.selected, true);
    input.value = '  '; f.find('form').dispatchEvent(event('submit'));
    assert.equal(f.find('dialog').open, true);
    input.value = ' Casa '; f.find('form').dispatchEvent(event('submit'));
    assert.equal(await result, 'Casa'); assert.equal(input.value, '');
});
for (const mode of ['confirm', 'prompt']) test(`${mode} cancels on Escape and clears content on lock`, async () => {
    const f = fixture(); const result = f.dialogs[mode]('Texto sintético', ...(mode === 'prompt' ? ['Nome sintético'] : []));
    const cancel = event('cancel'); f.find('dialog').dispatchEvent(cancel);
    assert.equal(cancel.defaultPrevented, true); assert.equal(await result, mode === 'prompt' ? null : false);
    const second = f.dialogs[mode]('Outro texto sintético', ...(mode === 'prompt' ? ['Outro nome'] : []));
    f.doc.restored = false; f.dialogs.cancel();
    assert.equal(await second, mode === 'prompt' ? null : false); assert.equal(f.doc.restored, false);
    assert.ok(f.nodes.filter(n => n.tag === 'dialog').every(n => n.removed && !n.open && !n.children.length));
    assert.ok(f.nodes.filter(n => n.tag === 'input' || n.tag === 'p').every(n => !n.value && !n.textContent));
});
test('opening another dialog cancels the previous pending action', async () => {
    const f = fixture(); const first = f.dialogs.confirm('Primeiro'); const second = f.dialogs.prompt('Segundo', 'Pasta');
    assert.equal(await first, false); f.dialogs.cancel(); assert.equal(await second, null);
});

test('discard dialog uses its own heading/action, without deletion wording', async () => {
    const f = fixture(); const result = f.dialogs.confirm('Perdes o que escreveste. Continuar?', 'Alterações por guardar', 'Continuar');
    assert.equal(f.find('h2').textContent, 'Alterações por guardar');
    assert.deepEqual(f.nodes.filter(n => n.tag === 'button').map(n => n.textContent), ['Cancelar', 'Continuar']);
    f.dialogs.cancel(); assert.equal(await result, false);
});
