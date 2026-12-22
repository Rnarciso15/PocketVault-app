// SPDX-License-Identifier: AGPL-3.0-only
// O seletor do site guarda a escolha em «pv-lang», a chave que o cofre Web lê (mesma origem).
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const source = fs.readFileSync(path.join(__dirname, '..', 'language-switch.js'), 'utf8');

test('o seletor guarda a escolha explícita na chave do cofre Web', () => {
  assert.match(source, /const KEY = 'pv-lang'/);
  assert.match(source, /remember\(language\(link\)\)/);
});

test('o idioma da página vista é sempre o guardado', () => {
  assert.match(source, /remember\(document\.documentElement\.lang/);
});

test('o cofre Web lê a mesma chave', () => {
  const vault = fs.readFileSync(path.join(__dirname, '..', '..', 'src', 'PocketVault.Web', 'Client', 'i18n', 'i18n.js'), 'utf8');
  assert.match(vault, /const KEY = "pv-lang"/);
});
