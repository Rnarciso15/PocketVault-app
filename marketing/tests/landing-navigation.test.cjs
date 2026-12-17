// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const marketingRoot = path.join(__dirname, '..');

test('Portuguese landing keeps Web sign-in as a secondary navigation link', () => {
  const html = fs.readFileSync(path.join(marketingRoot, 'index.html'), 'utf8');

  assert.match(html, /<a class="nav-vault" href="https:\/\/pocketvault\.pt\/entrar">Abrir cofre Web<\/a>/);
  assert.doesNotMatch(html, /class="nav-launch"/);
});

test('English landing keeps Web sign-in as a secondary navigation link', () => {
  const html = fs.readFileSync(path.join(marketingRoot, 'en', 'index.html'), 'utf8');

  assert.match(html, /<a class="nav-vault" href="https:\/\/pocketvault\.pt\/entrar">Open web vault<\/a>/);
  assert.doesNotMatch(html, /class="nav-launch"/);
});
