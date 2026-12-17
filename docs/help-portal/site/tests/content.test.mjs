// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import { parseArticleSource, translationDigest, translationIsCurrent, validateArticleSet, validateTranslationPairs } from '../scripts/content.mjs';

test('article source line endings remain stable for translation digests across checkouts', async () => {
  async function verify(folder) {
    for (const item of await readdir(folder, { withFileTypes: true })) {
      const file = new URL(`${item.name}${item.isDirectory() ? '/' : ''}`, folder);
      if (item.isDirectory()) await verify(file);
      else if (item.name.endsWith('.md')) assert.equal((await readFile(file)).includes(13), false,
        `Article source must use LF: ${item.name}`);
    }
  }
  await verify(new URL('../../content/', import.meta.url));
});

const frontMatter = (id, slug) => `---
id: ${id}
title: Artigo de teste
slug: ${slug}
description: Um artigo sintético para testar o compilador.
category: comecar
subcategory: primeiros-passos
tags: [teste]
keywords: [teste]
synonyms: []
intent: verificar conteúdo
type: concept
locale: pt-PT
platforms: [Windows Desktop]
plans: [Free]
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: fixture
status: published
reviewed: 2026-11-04
sources:
  - path: docs/overview.md
    evidence: fixture
related: []
prerequisites: []
limitations: []
changes: []
---
`;

test('article headings produce stable ids and a contextual TOC', () => {
  const article = parseArticleSource(`${frontMatter('PVH-T-0001', 'comecar/artigo')}
## Próximo passo\n\nTexto sintético.\n\n## Próximo passo`, 'artigo.md');
  assert.deepEqual(article.toc.map(item => item.id), ['proximo-passo', 'proximo-passo-2']);
  assert.match(article.html, /<h2 id="proximo-passo">/);
  assert.match(article.html, /<h2 id="proximo-passo-2">/);
});

test('raw HTML and executable links do not become active HTML', () => {
  const article = parseArticleSource(`${frontMatter('PVH-T-0002', 'comecar/seguro')}\n\n<img src=x onerror=alert(1)>\n\n[abrir](javascript:alert(1))`, 'seguro.md');
  assert.match(article.html, /&lt;img/);
  assert.doesNotMatch(article.html, /<img|href="javascript:/i);
});

test('duplicate YAML keys and invalid metadata fail closed', () => {
  assert.throws(() => parseArticleSource(`${frontMatter('PVH-T-0003', 'comecar/duplicado').replace('title: Artigo de teste', 'title: Primeiro\ntitle: Segundo')}`, 'duplicado.md'));
});

test('article sets reject duplicate ids and slugs', () => {
  const one = parseArticleSource(`${frontMatter('PVH-T-0004', 'comecar/igual')}Texto.`, 'um.md');
  const two = parseArticleSource(`${frontMatter('PVH-T-0004', 'comecar/igual')}Outro texto.`, 'dois.md');
  assert.throws(() => validateArticleSet([one, two]), /duplic/i);
});

test('translations share a logical id, point to an existing PT source, and use source digests', () => {
  const sourceText = `${frontMatter('PVH-T-0005', 'comecar/origem')}Texto fonte.`;
  const source = parseArticleSource(sourceText, 'pt-PT/origem.md');
  const translationText = frontMatter('PVH-T-0005', 'getting-started/source').replace('locale: pt-PT', 'locale: en').replace('title: Artigo de teste', 'title: Test article').replace('slug: getting-started/source', 'slug: getting-started/source').replace('locale: en\nplatforms:', `locale: en\ntranslation_source:\n  id: PVH-T-0005\n  locale: pt-PT\n  sha256: ${translationDigest(sourceText)}\n  product_version: fixture\nplatforms:`);
  const translation = parseArticleSource(translationText, 'en/translation.md');
  assert.doesNotThrow(() => validateTranslationPairs([source, translation]));
  assert.equal(translation.translation_source.sha256, translationDigest(sourceText));
  assert.equal(translationIsCurrent(translation, source, sourceText), true);
  assert.equal(translationIsCurrent(translation, source, `${sourceText}changed`), false);
  assert.throws(() => validateTranslationPairs([translation]), /origem da tradução não encontrado/);
});
