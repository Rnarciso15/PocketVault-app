// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Imagens, vídeos e legendas da Ajuda (2026-11-24): manifesto coerente, ficheiros leves, legendas válidas, sem dados pessoais,
// CSP só com media-src 'self' e traduções em dia.
import assert from 'node:assert/strict';
import { readFile, readdir, stat } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import { parse } from 'yaml';
import { translationDigest } from '../scripts/content.mjs';

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const media = path.resolve(site, '../media');
const content = path.resolve(site, '../content');
const manifest = JSON.parse(await readFile(path.join(media, 'manifest.json'), 'utf8'));
const filesBelow = async folder => (await Promise.all((await readdir(folder, { withFileTypes: true })).map(entry => entry.isDirectory() ? filesBelow(path.join(folder, entry.name)) : [path.join(folder, entry.name)]))).flat();
const markdown = (await filesBelow(content)).filter(file => file.endsWith('.md'));
const articles = await Promise.all(markdown.map(async file => { const text = await readFile(file, 'utf8'); return { file, text, meta: parse(/^---\r?\n([\s\S]*?)\r?\n---/.exec(text)[1]), body: /^---\r?\n[\s\S]*?\r?\n---\r?\n([\s\S]*)$/.exec(text)[1] }; }));

test('o manifesto lista todos os ficheiros da pasta de media e nenhum em falta', async () => {
  const names = (await readdir(media)).filter(name => name !== 'manifest.json');
  const listed = new Set(manifest.images.map(image => image.file));
  for (const video of manifest.videos.filter(item => item.dir === '.')) for (const suffix of ['.webm', '.mp4', '-poster.webp', '.pt-PT.vtt', '.en.vtt']) listed.add(`${video.base}${suffix}`);
  for (const name of names) assert.ok(listed.has(name), `ficheiro fora do manifesto: ${name}`);
  for (const name of listed) assert.ok(names.includes(name), `ficheiro do manifesto em falta: ${name}`);
});

test('imagens: WebP leve, com dimensões e marcadas como sintéticas', async () => {
  for (const image of manifest.images) {
    const file = path.join(media, image.file);
    const bytes = (await stat(file)).size;
    assert.ok(bytes < 150_000, `${image.file} deve ser leve (${bytes} bytes)`);
    assert.equal(image.synthetic, !['brand-logo', 'external-page'].includes(image.kind), `${image.file}: sintética, exceto logótipos e páginas de terceiros`);
    assert.ok(image.height > 0 && image.width >= (image.kind === 'brand-logo' ? 400 : image.file.includes('-movel-') ? 390 : image.file.startsWith('ext-') || image.file.includes('-tutorial-') ? 360 : 900), `${image.file} dimensões`);
    const head = (await readFile(file)).subarray(0, 12).toString('latin1');
    assert.ok(head.startsWith('RIFF') && head.endsWith('WEBP'), `${image.file} é WebP`);
  }
});

test('vídeos: WebM e MP4 abaixo de 1 MB, poster e legendas pt-PT e en com tempos crescentes', async () => {
  assert.ok(manifest.videos.length >= 7);
  for (const video of manifest.videos) {
    const folder = path.resolve(media, video.dir);
    for (const extension of ['webm', 'mp4']) assert.ok((await stat(path.join(folder, `${video.base}.${extension}`))).size < 1_000_000, `${video.id}.${extension} tamanho razoável`);
    assert.ok((await stat(path.join(folder, `${video.base}-poster.webp`))).size < 150_000);
    assert.ok(video.duration >= 5 && video.duration <= 90, `${video.id} é um vídeo curto (máx. 90 s)`);
    assert.ok(video.title['pt-PT'] && video.title.en);
    for (const code of ['pt-PT', 'en']) {
      const vtt = (await readFile(path.join(folder, `${video.base}.${code}.vtt`), 'utf8')).replace(/\r\n/g, '\n');
      assert.ok(vtt.startsWith('WEBVTT\n'), `${video.id}.${code} começa por WEBVTT`);
      const cues = [...vtt.matchAll(/^(\d\d):(\d\d):(\d\d)\.(\d{3}) --> (\d\d):(\d\d):(\d\d)\.(\d{3})$/gm)].map(match => [(+match[1]) * 3600 + (+match[2]) * 60 + (+match[3]) + (+match[4]) / 1000, (+match[5]) * 3600 + (+match[6]) * 60 + (+match[7]) + (+match[8]) / 1000]);
      assert.ok(cues.length >= 2, `${video.id}.${code} tem legendas`);
      cues.forEach(([start, end], index) => { assert.ok(end > start, `${video.id}.${code}: legenda ${index + 1} termina depois de começar`); if (index) assert.ok(start >= cues[index - 1][1] - 0.001, `${video.id}.${code}: sem sobreposição`); });
    }
  }
});

test('nenhuma imagem, legenda ou manifesto contém caminhos reais, emails reais ou o nome do utilizador do Windows', async () => {
  const forbidden = /C:\\Users|\\Users\\|AppData|rodri|@gmail\.|@hotmail\.|@outlook\./i;
  for (const name of (await readdir(media)).filter(item => /\.(vtt|json)$/.test(item))) assert.doesNotMatch(await readFile(path.join(media, name), 'utf8'), forbidden, `${name} não pode ter dados pessoais`);
  for (const article of articles) assert.doesNotMatch(article.text, /C:\\Users|\\Users\\rodri|AppData\\Local\\Temp|@gmail\./i, `${path.basename(article.file)} sem caminhos ou emails reais`);
});

test('cada imagem de artigo tem alt descritivo e cada vídeo existe no manifesto; os artigos publicados não têm secção «Por confirmar» nem aviso de rascunho', () => {
  const videoIds = new Set(manifest.videos.map(video => video.id));
  for (const article of articles) {
    for (const [, alt, target] of article.body.matchAll(/!\[([^\]]*)\]\(([^)]+)\)/g)) {
      assert.ok(alt.length >= 30, `${article.meta.id}: alt curto em ${target}`);
    }
    for (const [, id] of article.body.matchAll(/```video\r?\n([a-z0-9-]+)\r?\n```/g)) assert.ok(videoIds.has(id), `${article.meta.id}: vídeo desconhecido ${id}`);
    if (article.meta.status === 'published' && /^PVH-ARTICLE-00(02|04|05|09|27|29|30|4[3-9]|51)$/.test(article.meta.id)) assert.doesNotMatch(article.body, /Por confirmar|To be confirmed|Estado deste texto|Status of this text/, `${article.meta.id} publicado sem pendências`);
    const newest = /^PVH-ARTICLE-00(4\d|50)$/.test(article.meta.id);
    if (newest) {
      for (const section of article.meta.locale === 'pt-PT' ? ['## Resumo', '## Resultado esperado', '## Problemas comuns'] : ['## Summary', '## Expected result', '## Common problems']) assert.ok(article.body.includes(section), `${article.meta.id}: falta ${section}`);
    }
  }
});

test('cada tradução inglesa aponta para o digest atual da origem portuguesa (corre update-translation-digests.mjs se falhar)', () => {
  for (const article of articles.filter(item => item.meta.translation_source)) {
    const source = articles.find(item => item.meta.id === article.meta.translation_source.id && item.meta.locale === 'pt-PT');
    assert.ok(source, `${article.meta.id}: origem em falta`);
    assert.equal(article.meta.translation_source.sha256, translationDigest(source.text), `${article.meta.id}: digest desatualizado`);
    assert.equal(article.meta.translation_source.product_version, source.meta.product_version);
  }
});

test('a política de segurança do build e do servidor de pré-visualização só acrescentam media-src \'self\' e mapeiam webm, mp4 e vtt', async () => {
  for (const file of ['scripts/build.mjs', 'scripts/serve.mjs']) {
    const text = await readFile(path.join(site, file), 'utf8');
    const policy = /default-src 'none'[^"`]*/.exec(text)[0];
    assert.match(policy, /media-src 'self'/);
    assert.doesNotMatch(policy, /unsafe-|\*|https?:|data:|blob:/);
    for (const extension of ['webm', 'mp4', 'vtt']) assert.ok(text.includes(extension), `${file} mapeia .${extension}`);
  }
});

test('o vídeo nunca arranca sozinho nem entra em ciclo (prefers-reduced-motion respeitado)', async () => {
  const build = await readFile(path.join(site, 'scripts/build.mjs'), 'utf8');
  const tag = /<video [^`]*?>/.exec(build)[0];
  assert.match(tag, /\bcontrols\b/);
  assert.match(tag, /preload="none"/);
  assert.match(tag, /poster=/);
  assert.doesNotMatch(tag, /\bautoplay\b|\bloop\b/);
});
