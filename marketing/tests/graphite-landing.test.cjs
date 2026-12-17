// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '..');

test('CSS preserva caracteres Unicode válidos', () => {
  const css = fs.readFileSync(path.join(root, 'styles.css'), 'utf8');
  assert.doesNotMatch(css, /âˆ|â—|Ã[\u0080-\u00bf]|\uFFFD/);
});

for (const page of ['index.html', 'en/index.html']) {
  test(`${page}: tema grafite com captura do Desktop`, () => {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    assert.match(html, /data-theme="dark"/);
    assert.match(html, /name="color-scheme" content="dark"/);
    assert.doesNotMatch(html, /theme-toggle|assets\/generated/);
    assert.match(html, /assets\/showcase\/desktop-entries-1440\.webp/);
    assert.match(html, /id="como-funciona"/);
    assert.match(html, /id="funcionalidades"/);
    assert.match(html, /id="lancamento"/);
    assert.match(html, /href="https:\/\/www\.linkedin\.com\/in\/rodrigo-narciso-21886a304\/"[^>]*aria-label="(?:LinkedIn de Rodrigo Narciso|Rodrigo Narciso on LinkedIn)"/);
    assert.match(html, /<a class="footer-linkedin"[^>]*><img[^>]*alt=""/);
    assert.doesNotMatch(html, /\son\w+=|style="|unsafe-inline|unsafe-eval/);
    assert.doesNotMatch(html, /<[^>]*\bdata-reveal\b[^>]*\bdata-reveal\b[^>]*>/);
  });
}

test('só a landing carrega a galeria do produto', () => {
  assert.match(fs.readFileSync(path.join(root, 'main.js'), 'utf8'), /product-showcase\.js/);
  assert.doesNotMatch(fs.readFileSync(path.join(root, 'public-pages.js'), 'utf8'), /product-showcase\.js/);
});

test('o body adapta-se ao viewport útil', () => {
  const css = fs.readFileSync(path.join(root, 'styles.css'), 'utf8');
  assert.doesNotMatch(css, /body\s*\{[^}]*min-width:\s*320px/s);
});

test('ajuda liga a documentos estáticos e formulários detetam backend indisponível', () => {
  for (const page of ['index.html', 'en/index.html']) {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    assert.match(html, /href="https:\/\/help\.pocketvault\.pt\/(?:en|pt-PT)\/"/);
    assert.match(html, /href="\/(?:en\/)?feedback\/index\.html"/);
    assert.match(html, /data-testimonials hidden/);
    assert.match(html, /connect-src 'none'/);
  }
  const js = fs.readFileSync(path.join(root, 'public-forms.js'), 'utf8');
  assert.match(js, /csrfToken\(\)\.catch/);
  assert.match(js, /form\.hidden = true/);
  assert.match(js, /temporariamente indisponível/);
});

test('refinamento aprovado dá hierarquia a offline, FAQ, download e rodapé', () => {
  for (const page of ['index.html', 'en/index.html']) {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    assert.match(html, /assets\/illustrations\/offline\.svg/);
    assert.match(html, /class="local-benefits"/);
    assert.match(html, /class="faq-header"/);
    assert.match(html, /class="footer-help"/);
    assert.match(html, /class="store-badge download-button"/);
  }
});

test('o LinkedIn é discreto, acessível e azul no rodapé PT/EN', () => {
  const css = fs.readFileSync(path.join(root, 'styles.css'), 'utf8');
  assert.match(css, /\.footer-linkedin\s*\{[^}]*width:\s*44px/);
  assert.match(css, /\.footer-linkedin img\s*\{[^}]*object-fit:\s*contain/);
  assert.doesNotMatch(css, /\.footer-linkedin[^}]*filter:/);
  for (const page of ['index.html', 'en/index.html']) {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    assert.match(html, /target="_blank" rel="noopener noreferrer"/);
  }
});

test('a informação de privacidade dos formulários abre o diálogo legal na própria página, com a página estática como alternativa', () => {
  for (const page of ['feedback/index.html', 'support/index.html', 'en/feedback/index.html', 'en/support/index.html']) {
    const html = fs.readFileSync(path.join(root, page), 'utf8');
    assert.match(html, /href="\/(?:privacidade|privacy)\/" data-legal-document="privacy"/);
  }
});
