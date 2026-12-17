// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Página «Instalar a extensão»: guia PT/EN, CSP estrita e descarga só visível quando o ZIP publicado existe e a soma confere.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');

const root = path.join(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');

for (const file of ['extension/index.html', 'en/extension/index.html']) {
  test(`${file}: guia de três passos, sem scripts nem estilos inline e fora dos motores de pesquisa`, () => {
    const html = read(file);
    assert.match(html, /name="robots" content="noindex"/);
    assert.equal((html.match(/<details/g) || []).length, 3);
    assert.match(html, /chrome:\/\/extensions/);
    assert.doesNotMatch(html, /<script(?![^>]*\bsrc=)[^>]*>[^<]|\sstyle="|\son\w+=|unsafe-inline/i);
  });

  test(`${file}: a descarga só fica visível com o ZIP publicado e a soma SHA-256 certa`, () => {
    const html = read(file);
    const sum = html.match(/<code>([0-9a-f]{64})<\/code>/)?.[1];
    assert.ok(sum, 'soma SHA-256 visível');
    const visible = !/data-extension-download hidden/.test(html);
    const zip = path.join(root, 'assets/extension/pocketvault-extension-0.1.0.zip');
    if (visible) {
      assert.ok(fs.existsSync(zip), 'descarga visível sem ZIP publicado');
      assert.equal(crypto.createHash('sha256').update(fs.readFileSync(zip)).digest('hex'), sum);
    } else {
      assert.match(html, /data-extension-unavailable/);
    }
  });
}
