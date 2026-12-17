// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const pages = [
  ['privacidade/index.html', 'pt-PT'], ['privacy/index.html', 'en'],
  ['termos/index.html', 'pt-PT'], ['terms/index.html', 'en'],
  ['cookies/index.html', 'pt-PT'], ['en/cookies/index.html', 'en']
];
const read = (p) => fs.readFileSync(path.join(root, p), 'utf8');

for (const [file, lang] of pages) {
  test(`${file}: página permanente ${lang}, com CSP estrita, data e sem referências comerciais`, () => {
    const html = read(file);
    assert.match(html, new RegExp(`<html lang="${lang}"`));
    assert.match(html, /Content-Security-Policy/);
    assert.match(html, /default-src 'none'/);
    assert.doesNotMatch(html, /<script(?![^>]*\bsrc=)[^>]*>|\son[a-z]+=|style="/i);
    assert.match(html, /2026-12-16/);
    assert.match(html, /<h1/);
    assert.doesNotMatch(html, /Stripe|Pro Cloud|Lifetime Local|plano Família|Family plan|reembols|refund/i);
  });
}

test('sitemap inclui as páginas legais', () => {
  const sitemap = read('sitemap.xml');
  for (const p of ['/privacidade/', '/privacy/', '/termos/', '/terms/', '/cookies/', '/en/cookies/'])
    assert.ok(sitemap.includes(p), p);
});
