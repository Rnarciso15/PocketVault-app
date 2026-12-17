// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const BMC = 'https://buymeacoffee.com/pocketvault';
const COMMERCIAL = /Stripe|Lifetime|Pro Cloud|Família|Family plan|checkout|€|\bcompra única\b|one-time purchase/i;

for (const file of ['index.html', 'en/index.html']) {
  test(`${file}: sem planos, preços, pagamentos, licenças nem funcionalidades Premium`, () => {
    const html = fs.readFileSync(path.join(__dirname, '..', file), 'utf8');
    assert.doesNotMatch(html, COMMERCIAL);
    assert.doesNotMatch(html, /id="versoes"|plan-price|plan-family|storage-options/);
    assert.doesNotMatch(html, /(?:beta|0\.5\.3)[^<]*available for testing|beta[^<]*disponível para testes/i);
  });
}

for (const file of ['index.html', 'en/index.html']) {
  test(`${file}: Buy Me a Coffee é só uma ligação externa discreta, sem scripts nem widgets`, () => {
    const html = fs.readFileSync(path.join(__dirname, '..', file), 'utf8');
    const links = [...html.matchAll(/<a [^>]*href="https:\/\/buymeacoffee\.com\/[^"]*"[^>]*>/g)].map(match => match[0]);
    assert.equal(links.length, 1);
    assert.ok(links[0].includes(`href="${BMC}"`));
    assert.match(links[0], /rel="noopener noreferrer"/);
    assert.doesNotMatch(html, /<script[^>]*buymeacoffee|<iframe|cdnjs\.buymeacoffee|bmc-widget/i);
    assert.match(html, /id="funcionalidades"/);
    assert.match(html, /cloud/i);
  });
}
