// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// As páginas antigas guide e trust só redirecionam: o conteúdo vive no Centro de Ajuda.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const pages = [
  ['guide/index.html', 'https://help.pocketvault.pt/pt-PT/comecar/'], ['en/guide/index.html', 'https://help.pocketvault.pt/en/'],
  ['trust/index.html', 'https://help.pocketvault.pt/pt-PT/seguranca/'], ['en/trust/index.html', 'https://help.pocketvault.pt/en/security/']
];

for (const [page, target] of pages) {
  test(`${page}: redireciona para o Centro de Ajuda sem repetir o conteúdo`, () => {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    assert.ok(html.includes(`<meta http-equiv="refresh" content="0; url=${target}">`));
    assert.ok(html.includes(`<a class="button button-primary" href="${target}">`));
    assert.ok(html.includes(`<link rel="canonical" href="${target}">`));
    assert.doesNotMatch(html, /<script|<video|<img\b|<form/);
  });
}
