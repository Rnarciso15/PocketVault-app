// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Rodapé único em todas as páginas públicas PT/EN: gerado a partir de design-system/components/footer (build/apply-footer.mjs),
// com Termos, Cookies e Privacidade a abrir o diálogo na própria página (nunca uma ligação para a landing).
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8').replace(/\r\n/g, '\n');
const footerOf = html => (html.match(/<footer\b[\s\S]*?<\/footer>/) || [''])[0];
const loadApply = () => import(require('node:url').pathToFileURL(path.join(root, 'build/apply-footer.mjs')).href);

test('todas as páginas públicas têm exatamente o rodapé oficial (apply-footer --check)', async () => {
  const { pages, expected } = await loadApply();
  const files = pages();
  assert.ok(files.length >= 14, `páginas encontradas: ${files.length}`);
  for (const file of files) {
    const html = fs.readFileSync(file, 'utf8').replace(/\r\n/g, '\n');
    assert.equal(footerOf(html), expected(file, html), `${path.relative(root, file)}: rodapé diferente do oficial; correr node build/apply-footer.mjs`);
  }
});

test('o rodapé tem 3 documentos legais em diálogo, preferências de cookies e nenhum redirecionamento para a landing', async () => {
  const { pages } = await loadApply();
  for (const file of pages()) {
    const footer = footerOf(fs.readFileSync(file, 'utf8'));
    const name = path.relative(root, file);
    assert.deepEqual([...footer.matchAll(/data-legal-document="(\w+)"/g)].map(m => m[1]), ['terms', 'cookies', 'privacy'], `${name}: botões legais`);
    assert.match(footer, /data-consent-open/, `${name}: botão de preferências de cookies`);
    assert.doesNotMatch(footer, /#legal=|<dialog|Minuta|Draft|draft-mark/, `${name}: ligação para a landing ou minuta no rodapé`);
    assert.match(footer, /buymeacoffee\.com\/pocketvault/, `${name}: apoio voluntário`);
  }
});

test('o diálogo legal já não é marcação duplicada nas páginas: o módulo partilhado trata de tudo', async () => {
  const { pages } = await loadApply();
  for (const file of pages()) {
    const html = fs.readFileSync(file, 'utf8');
    assert.doesNotMatch(html, /<dialog class="legal-dialog"|data-legal-panel=/, `${path.relative(root, file)}: diálogo legal estático`);
    assert.doesNotMatch(html, /href="[^"]*#legal=/, `${path.relative(root, file)}: ligação #legal= em vez do diálogo`);
  }
  assert.match(read('legal-dialog.js'), /mountLegalDialog/);
  assert.match(read('public-pages.js'), /legal-dialog\.js/);
  assert.match(read('main.js'), /legal-dialog\.js/);
});

test('o LinkedIn do rodapé da página inicial é o mesmo e vetorial em PT/EN', () => {
  const links = ['index.html', 'en/index.html'].map(f => read(f).match(/<a class="footer-linkedin" href="([^"]+)"/)[1]);
  assert.equal(links[0], links[1]);
  assert.match(links[0], /^https:\/\/www\.linkedin\.com\/in\//);
});
