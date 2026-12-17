// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const pages = [
  {
    file: 'index.html',
    storeBadge: 'microsoft-store-pt-pt.svg',
  },
  {
    file: path.join('en', 'index.html'),
    storeBadge: 'microsoft-store-en-us.svg',
  }
];

for (const page of pages) {
  test(`${page.file} presents a Desktop capture and one Microsoft Store badge`, () => {
    const html = fs.readFileSync(path.join(root, page.file), 'utf8');
    const hero = html.slice(html.indexOf('<section class="hero'), html.indexOf('</section>', html.indexOf('<section class="hero')));

    assert.match(hero, /assets\/showcase\/desktop-entries-1440\.webp/);
    assert.ok(hero.includes(`<a class="store-badge" href="https://apps.microsoft.com/detail/9P9BGVMS9VXL"><img src="${page.file === 'index.html' ? '' : '../'}assets/${page.storeBadge}"`));
    assert.equal((hero.match(/class="store-badge"/g) || []).length, 1);
    assert.doesNotMatch(html, /first public release is being prepared|primeira versão pública está em preparação/i);
  });

  test(`${page.file} orders benefits before features and download`, () => {
    const html = fs.readFileSync(path.join(root, page.file), 'utf8');
    const positions = [
      html.indexOf('id="como-funciona"'),
      html.indexOf('id="funcionalidades"'),
      html.indexOf('id="faq-title"'),
      html.indexOf('id="lancamento"')
    ];

    assert.ok(positions.every(position => position >= 0));
    assert.deepEqual(positions, [...positions].sort((a, b) => a - b));
    assert.equal((html.match(/href="https:\/\/apps\.microsoft\.com\/detail\/9P9BGVMS9VXL"/g) || []).length, 2);
    assert.doesNotMatch(html.slice(html.indexOf('class="plan-cards"'), html.indexOf('id="faq-title"')), /class="button button-(?:primary|outline)"/);
    assert.doesNotMatch(html, /Stripe|Lifetime|Pro Cloud|Família|Family plan|€/);
  });
}

test('both landings present three feature cards without prerelease statuses', () => {
  for (const page of pages) {
    const html = fs.readFileSync(path.join(root, page.file), 'utf8');
    assert.equal((html.match(/<article class="plan">/g) || []).length, 3);
    assert.doesNotMatch(html, /plan-comparison-table|Em validação|In validation/);
    assert.match(html, /class="footer-support"[^>]+><img [^>]+buy-me-a-coffee\.png/);
  }
});
