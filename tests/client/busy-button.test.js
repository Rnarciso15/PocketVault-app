// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { setButtonBusy, withBusyButton } from '../../src/PocketVault.Web/Client/ui/busy-button.js';
import { FakeDocument } from './helpers/fake-dom.js';

const css = readFileSync(new URL('../../src/PocketVault.Web/wwwroot/css/base.css', import.meta.url), 'utf8');

test('o botão ocupado mostra spinner e frase, fica desativado e repõe o conteúdo original (ícone incluído)', () => {
    const doc = new FakeDocument();
    const button = doc.createElement('button');
    const icon = doc.createElement('svg');
    const label = doc.createElement('span'); label.textContent = 'Guardar';
    button.append(icon, label);
    setButtonBusy(button, true, 'A guardar…');
    assert.equal(button.disabled, true);
    assert.equal(button.dataset.busy, '');
    assert.equal(button.attributes.get('aria-busy'), 'true');
    assert.equal(button.childNodes[0].className, 'pv-spinner pv-spinner--inline');
    assert.equal(button.childNodes[0].attributes.get('aria-hidden'), 'true');
    assert.equal(button.textContent, 'A guardar…');
    setButtonBusy(button, true, 'A enviar…');
    assert.equal(button.textContent, 'A enviar…');
    assert.equal(button.childNodes.length, 2);
    setButtonBusy(button, false);
    assert.deepEqual(button.childNodes, [icon, label]);
    assert.equal(button.disabled, false);
    assert.equal(button.dataset.busy, undefined);
    assert.equal(button.attributes.has('aria-busy'), false);
});

test('withBusyButton repõe o botão mesmo com erro e ignora um segundo clique enquanto decorre', async () => {
    const doc = new FakeDocument();
    const button = doc.createElement('button'); button.textContent = 'Enviar';
    let calls = 0; let release;
    const first = withBusyButton(button, 'A enviar…', () => { calls++; return new Promise(resolve => { release = resolve; }); });
    assert.equal(await withBusyButton(button, 'A enviar…', async () => { calls++; }), undefined);
    assert.equal(calls, 1);
    release(); await first;
    assert.equal(button.textContent, 'Enviar');
    await assert.rejects(withBusyButton(button, 'A enviar…', async () => { throw new Error('falhou'); }), /falhou/);
    assert.equal(button.disabled, false);
    assert.equal(button.textContent, 'Enviar');
});

test('o CSS do spinner usa só tokens, roda com a classe de botão ocupado e pára com prefers-reduced-motion', () => {
    assert.match(css, /\.pv-spinner--inline\s*\{[^}]*border-top-color:\s*currentColor/);
    assert.match(css, /\[data-busy\] > \.pv-spinner\s*\{[^}]*animation:\s*pv-spin/);
    assert.match(css, /prefers-reduced-motion: reduce\)\s*\{\s*\[data-busy\] > \.pv-spinner \{ animation: none; \}/);
});

test('desbloquear: usa o padrão do botão ocupado, dá um quadro de pintura e o ecrã mostra o P azul, não um cadeado', () => {
    const page = readFileSync(new URL('../../src/PocketVault.Web/Client/security/vault-page.js', import.meta.url), 'utf8');
    const razor = readFileSync(new URL('../../src/PocketVault.Web/Components/Pages/Vault.razor', import.meta.url), 'utf8').replace(/\r\n/g, '\n');
    assert.match(page, /setButtonBusy\(e\.unlock, on, t\("A desbloquear…"\)\)/);
    assert.match(page, /deriving\(true\);\s*updateSkeleton\(\);\s*await paintFrame\(\);/);
    assert.match(page, /e\.status\.textContent = "";\s*deriving\(true\)/);
    assert.doesNotMatch(razor, /pv-unlock__symbol/);
    assert.match(razor, /<div class="pv-unlock__main">\s*<img class="pv-gate__logo" src="\/images\/pocketvault-primary-blue\.png"/);
});
