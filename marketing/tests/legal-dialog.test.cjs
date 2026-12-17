// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Diálogo legal partilhado (design-system/components/legal): só abre painéis existentes e o conteúdo é dados, nunca HTML.
const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const base = path.join(__dirname, '../../design-system/components/legal/');
const load = name => import(pathToFileURL(base + name).href);

test('ligações #legal= abrem apenas documentos conhecidos', async () => {
  const { legalDocumentFromHash } = await load('legal-dialog.js');
  for (const name of ['terms', 'cookies', 'privacy']) assert.equal(legalDocumentFromHash(`#legal=${name}`), name);
  for (const hash of ['#legal=other', '#legal=privacy&next=evil', '#legal=<script>', '#privacy', '', undefined, '#legal=']) {
    assert.equal(legalDocumentFromHash(hash), null, String(hash));
  }
});

test('PT e EN têm os mesmos 3 documentos com a mesma estrutura, versão datada e sem HTML nos textos', async () => {
  const { LEGAL_CONTENT } = await load('legal-content.js');
  const shape = locale => Object.entries(LEGAL_CONTENT[locale].documents).map(([name, doc]) => [name, doc.sections.length]);
  assert.deepEqual(shape('pt-PT').map(x => x[0]), ['terms', 'cookies', 'privacy']);
  assert.deepEqual(shape('pt-PT'), shape('en'));
  for (const locale of Object.keys(LEGAL_CONTENT)) {
    assert.ok(LEGAL_CONTENT[locale].meta && LEGAL_CONTENT[locale].close);
    for (const doc of Object.values(LEGAL_CONTENT[locale].documents)) {
      assert.match(doc.updated, /2026/);
      for (const section of doc.sections) {
        assert.ok(section.title && section.paragraphs.length);
        for (const part of section.paragraphs.flat()) {
          const text = typeof part === 'string' ? part : part.text;
          assert.doesNotMatch(text, /<[a-z/]/i, `${locale}: HTML num texto legal`);
          if (typeof part !== 'string') assert.match(part.href, /^(\/[^/]|https:\/\/www\.cnpd\.pt\/)/, `${locale}: ligação inesperada ${part.href}`);
        }
      }
    }
  }
});

test('o módulo não usa innerHTML nem estilos em linha (CSP) e só depende dos tokens --pv-*', async () => {
  const fs = require('node:fs');
  const js = fs.readFileSync(base + 'legal-dialog.js', 'utf8');
  const css = fs.readFileSync(base + 'legal.css', 'utf8');
  assert.doesNotMatch(js, /innerHTML|outerHTML|insertAdjacentHTML|\.style\b|setAttribute\("style"|eval\(|fetch\(|XMLHttpRequest/);
  assert.doesNotMatch(css, /#[0-9a-f]{3,8}\b(?![^{]*\{)/i);
  assert.doesNotMatch(css.replace(/rgb\([^)]*\)/g, ''), /var\(--(?!pv-)/);
});
