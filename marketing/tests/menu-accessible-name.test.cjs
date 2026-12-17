// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Auditoria de acessibilidade de 2026-11-10: o botão do menu móvel tem nome constante; o estado vai só em aria-expanded.
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const test = require('node:test');
const path = require('node:path');

const read = file => readFileSync(path.join(__dirname, '..', file), 'utf8').replace(/\r\n/g, '\n');

test('o botão do menu não muda de nome ao abrir ou fechar', () => {
  const script = read('navigation.js').replace(/^\s*\/\/.*$/gm, '');
  assert.doesNotMatch(script, /Abrir menu de navegação|Fechar menu de navegação|Open navigation menu|Close navigation menu/);
  assert.match(script, /'Menu de navegação'/);
  assert.match(read('index.html'), /class="menu-toggle"[^>]*aria-expanded="false" aria-label="Menu de navegação"/);
  assert.match(read('en/index.html'), /class="menu-toggle"[^>]*aria-expanded="false" aria-label="Navigation menu"/);
});
