// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { detectLanguage, normalizeLanguage, setLanguage, t, tf } from '../../src/PocketVault.Web/Client/i18n/i18n.js';
import { EN } from '../../src/PocketVault.Web/Client/i18n/en.js';

const memory = (value) => ({ getItem: () => value, setItem() {} });

test('idioma: guardado ganha ao do browser, EN do browser é respeitado, PT é o padrão', () => {
    assert.equal(normalizeLanguage('en-GB'), 'en');
    assert.equal(normalizeLanguage('pt-BR'), 'pt-PT');
    assert.equal(normalizeLanguage('fr'), null);
    assert.equal(detectLanguage({ language: 'en-US' }, memory(null)), 'en');
    assert.equal(detectLanguage({ language: 'en-US' }, memory('pt-PT')), 'pt-PT');
    assert.equal(detectLanguage({ language: 'fr' }, memory(null)), 'pt-PT');
});

test('t(): PT devolve a origem, EN traduz, texto sem tradução fica em português e tf() não traduz valores', () => {
    setLanguage('pt-PT', { persist: false, doc: null });
    assert.equal(t('Continuar'), 'Continuar');
    setLanguage('en', { persist: false, doc: null });
    assert.equal(t('Continuar'), 'Continue');
    assert.equal(t('Texto que não existe no dicionário'), 'Texto que não existe no dicionário');
    assert.equal(tf('Olá {n}', { n: 'Continuar' }), 'Olá Continuar');
    setLanguage('pt-PT', { persist: false, doc: null });
});

test('dicionário EN: sem valores vazios nem travessões, e cobre os textos estáticos de Vault.razor', () => {
    for (const [pt, en] of Object.entries(EN)) {
        assert.ok(en.trim().length > 0, pt);
        assert.ok(!/[—–]/.test(en), `travessão em: ${en}`);
    }
    const dir = new URL('../../src/PocketVault.Web/Components/', import.meta.url);
    const razor = ['Pages/Vault.razor', 'Pages/Account.razor', 'Pages/AccountPasswordRecovery.razor', 'Pages/NotFound.razor', 'Pages/Error.razor', 'Layout/MainLayout.razor', 'Layout/SiteFooter.razor']
        .map(f => fs.readFileSync(new URL(f, dir), 'utf8')).join('\n')
        .replace(/@\*[\s\S]*?\*@/g, '').replace(/@code[\s\S]*?(?=<|$)/g, '');
    const missing = [];
    for (const m of razor.matchAll(/>([^<>@{}]+)</g)) {
        const text = m[1].replace(/\s+/g, ' ').trim();
        if (/[A-Za-zÀ-ú]{3}/.test(text) && !EN[text] && !/^(PocketVault Web|PocketVault|Pocket|Vault|Português|English|Idioma · Language|ELIMINAR A MINHA CONTA|© 2026 PocketVault|Configuration\.GetValue|Ctrl \+ K|MD|KQL|SQL|JSON|XML|JavaScript|PowerShell|Website|Authenticator|Email|Passwords?)$/.test(text) && !/&lt;/.test(text)) missing.push(text);
    }
    assert.deepEqual(missing, []);
});
