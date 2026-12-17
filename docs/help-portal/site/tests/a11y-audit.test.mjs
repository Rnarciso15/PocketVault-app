// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Auditoria de acessibilidade de 2026-11-10: região viva persistente, menu com nome constante e imagens operáveis por teclado.
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const read = file => readFile(new URL(`../${file}`, import.meta.url), 'utf8').then(text => text.replace(/\r\n/g, '\n'));
const [main, build, i18n] = await Promise.all([read('src/main.js'), read('scripts/build.mjs'), read('scripts/i18n.mjs')]);

test('o HTML traz uma região viva persistente e os painéis de pesquisa deixam de ser a região viva', () => {
  assert.match(build, /<div id="live-status" class="visually-hidden" role="status" aria-live="polite" aria-atomic="true"><\/div><\/body>/);
  assert.doesNotMatch(build, /class="search-results"[^>]*aria-live|id="search-results" class="search-results"[^>]*aria-live/);
  assert.match(main, /const announce = message =>/);
  assert.match(main, /announce\(text\.results\(matches\.length\)\)/);
});

test('o aviso visual (toast) não duplica a leitura e o botão do menu não muda de nome', () => {
  assert.match(main, /notice\.setAttribute\('aria-hidden', 'true'\)/);
  assert.doesNotMatch(main, /menu\??\.setAttribute\('aria-label'/);
  assert.match(i18n, /menuOpen: 'Menu de navegação'/);
  assert.match(i18n, /menuOpen: 'Navigation menu'/);
});

test('as pesquisas têm nomes de landmark distintos e a tradução indisponível usa role=link', () => {
  assert.ok(build.includes('class="search hero-search" role="search" aria-label="${ui.heroSearchLabel}"'));
  assert.ok(build.includes('class="search" role="search" aria-label="${ui.searchLabel}"'));
  assert.ok(build.includes('<span role="link" lang="${otherLocale}" aria-disabled="true"'));
});

test('as imagens dos artigos abrem o visualizador também com Enter e Espaço', () => {
  assert.match(main, /image\.tabIndex = 0; image\.setAttribute\('role', 'button'\); image\.setAttribute\('aria-haspopup', 'dialog'\)/);
  assert.match(main, /event\.key === 'Enter' \|\| event\.key === ' '/);
});
