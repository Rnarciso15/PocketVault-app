// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import MarkdownIt from 'markdown-it';
import { createHash } from 'node:crypto';
import { parseDocument } from 'yaml';

const allowed = new Set(['id', 'title', 'slug', 'description', 'category', 'subcategory', 'tags', 'keywords', 'synonyms', 'intent', 'type', 'locale', 'platforms', 'plans', 'feature_status', 'product_version', 'status', 'reviewed', 'sources', 'related', 'prerequisites', 'limitations', 'changes', 'translation_source']);
const required = ['id', 'title', 'slug', 'description', 'category', 'subcategory', 'type', 'locale', 'status', 'reviewed', 'sources'];
const types = new Set(['tutorial', 'how-to', 'concept', 'reference', 'troubleshooting', 'faq', 'security', 'limitations', 'comparison']);
const statuses = new Set(['draft', 'review', 'published', 'retired']);
const locales = new Set(['pt-PT', 'en']);
const md = new MarkdownIt({ html: false, linkify: false, breaks: false, typographer: false });

const headingSlug = value => value.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^\p{L}\p{N} -]/gu, '').trim().replace(/\s+/g, '-');

export function parseArticleSource(source, sourcePath = 'article.md') {
  const match = /^---\r?\n([\s\S]*?)\r?\n---\r?\n([\s\S]*)$/.exec(source);
  if (!match) throw new Error(`${sourcePath}: front matter YAML em falta`);
  const document = parseDocument(match[1], { uniqueKeys: true, stringKeys: true });
  if (document.errors.length) throw new Error(`${sourcePath}: ${document.errors[0].message}`);
  const meta = document.toJS();
  if (!meta || typeof meta !== 'object' || Array.isArray(meta)) throw new Error(`${sourcePath}: metadata inválida`);
  for (const key of Object.keys(meta)) if (!allowed.has(key)) throw new Error(`${sourcePath}: campo desconhecido ${key}`);
  for (const key of required) if (meta[key] === undefined || meta[key] === '') throw new Error(`${sourcePath}: campo obrigatório ${key}`);
  for (const key of ['id', 'title', 'slug', 'description', 'category', 'subcategory', 'type', 'locale', 'status', 'reviewed']) if (typeof meta[key] !== 'string') throw new Error(`${sourcePath}: ${key} deve ser texto`);
  if (!/^PVH-[A-Z0-9-]+$/.test(meta.id) || !/^[a-z0-9-]+(?:\/[a-z0-9-]+)*$/.test(meta.slug)) throw new Error(`${sourcePath}: id ou slug inválido`);
  if (!types.has(meta.type) || !statuses.has(meta.status) || !locales.has(meta.locale)) throw new Error(`${sourcePath}: type, status ou locale inválido`);
  if (!Array.isArray(meta.sources) || meta.sources.length === 0 || meta.sources.some(item => !item?.path || !item?.evidence)) throw new Error(`${sourcePath}: sources requer path e evidence`);
  for (const key of ['tags', 'keywords', 'synonyms', 'platforms', 'plans', 'related', 'prerequisites', 'limitations', 'changes']) if (meta[key] !== undefined && (!Array.isArray(meta[key]) || meta[key].some(item => typeof item !== 'string'))) throw new Error(`${sourcePath}: ${key} deve ser uma lista de texto`);
  if (meta.translation_source !== undefined && (meta.locale !== 'en' || meta.translation_source.id !== meta.id || meta.translation_source.locale !== 'pt-PT' || !/^[a-f0-9]{64}$/.test(meta.translation_source.sha256) || typeof meta.translation_source.product_version !== 'string')) throw new Error(`${sourcePath}: translation_source inválido`);

  const tokens = md.parse(match[2], {});
  const seen = new Map();
  const toc = [];
  for (const token of tokens) {
    if (token.type !== 'heading_open') continue;
    const inline = tokens[tokens.indexOf(token) + 1];
    const text = (inline?.children ?? []).filter(child => child.type === 'text' || child.type === 'code_inline').map(child => child.content).join('');
    const base = headingSlug(text) || 'secao';
    const count = (seen.get(base) ?? 0) + 1;
    seen.set(base, count);
    const id = count === 1 ? base : `${base}-${count}`;
    token.attrSet('id', id);
    if (Number(token.tag.slice(1)) >= 2) toc.push({ id, title: text, level: Number(token.tag.slice(1)) });
  }
  const html = md.renderer.render(tokens, md.options, {});
  const text = tokens.filter(token => token.type === 'inline').flatMap(token => token.children ?? []).filter(token => ['text', 'code_inline'].includes(token.type)).map(token => token.content).join(' ');
  return { ...meta, meta, body: match[2], sourcePath, html, toc, plainText: text };
}

export function validateArticleSet(articles) {
  const ids = new Set();
  const slugs = new Set();
  for (const article of articles) {
    const key = `${article.locale}:${article.id}`;
    const slugKey = `${article.locale}:${article.slug}`;
    if (ids.has(key) || slugs.has(slugKey)) throw new Error(`ID ou slug duplicado: ${article.id} / ${article.slug} (${article.locale})`);
    ids.add(key);
    slugs.add(slugKey);
  }
}

export function validateTranslationPairs(articles) {
  for (const article of articles) {
    const source = article.translation_source;
    if (!source) continue;
    const original = articles.find(candidate => candidate.id === source.id && candidate.locale === source.locale);
    if (!original || original.locale !== 'pt-PT') throw new Error(`${article.id}: artigo de origem da tradução não encontrado`);
  }
}

export function translationDigest(source) {
  return createHash('sha256').update(source, 'utf8').digest('hex');
}

export function translationIsCurrent(article, source, sourceText) {
  return Boolean(source && typeof sourceText === 'string' && article.translation_source?.id === source.id && article.translation_source.locale === source.locale && article.translation_source.product_version === source.product_version && translationDigest(sourceText) === article.translation_source.sha256);
}
