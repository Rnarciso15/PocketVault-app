// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');

// Regressões da validação visual de 2026-11-24 ao formulário público de feedback.
const root = path.resolve(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');

test('os botões de contorno não herdam o fundo cinzento nativo (contraste do texto)', () => {
  assert.match(read('styles.css'), /\.button-outline\s*\{[^}]*background:\s*transparent/);
});

test('as escolhas usam controlos nativos com uma área de toque suficiente', () => {
  assert.match(read('public-pages.css'), /\.survey-option \{[^}]*min-block-size: var\(--pv-size-target\)/);
  assert.match(read('feedback/index.html'), /<legend>Onde usaste o PocketVault\?<\/legend>/);
});
