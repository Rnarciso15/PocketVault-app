// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '..');

test('a descarga encaminha para a Microsoft Store sem oferecer o instalador beta histórico', () => {
  for (const page of ['index.html', 'en/index.html']) {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    assert.match(html, /<a class="store-badge download-button" href="https:\/\/apps\.microsoft\.com\/detail\/9P9BGVMS9VXL">/);
    assert.match(html, /<title>PocketVault \| [^<]+<\/title>/);
    assert.doesNotMatch(html, /href="[^"\n]*(?:releases\/download|PocketVaultSetup\.exe)/i);
    assert.doesNotMatch(html, /0\.5\.3-beta\.1/);
    assert.doesNotMatch(html, /SHA-256|9cf3797dc8779f298b9552b0631879a6bd160515f433b2241327861b9888de9c/i);
    assert.match(html, /class="launch-panel"/i);
  }
});

test('CSP da landing mantém scripts same-origin sem relaxações inseguras', () => {
  const csp = fs.readFileSync(path.join(root, 'web.config'), 'utf8');
  assert.match(csp, /script-src 'self'/);
  assert.doesNotMatch(csp, /unsafe-inline|unsafe-eval/i);
});

test('o site público força HTTPS por um ano sem alargar a política aos subdomínios', () => {
  const config = fs.readFileSync(path.join(root, 'web.config'), 'utf8');
  assert.match(config, /<add name="Strict-Transport-Security" value="max-age=31536000"\s*\/>/);
  assert.doesNotMatch(config, /includeSubDomains|preload/i);
});

test('o URL estável de descarga não redireciona enquanto não houver distribuição académica', () => {
  const config = fs.readFileSync(path.join(root, 'downloads/web.config'), 'utf8');
  assert.match(config, /<match url="\^PocketVaultSetup\\\.exe\$"/i);
  assert.match(config, /action type="CustomResponse" statusCode="404"/i);
  assert.doesNotMatch(config, /type="Redirect"|releases\/latest/);
});
