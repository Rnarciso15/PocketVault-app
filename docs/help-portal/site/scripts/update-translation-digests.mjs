// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Atualiza, em cada tradução inglesa, o digest SHA-256 e a versão de referência do artigo PT-PT de origem (ver article-schema.md).
// Correr DEPOIS de rever o texto português e de rever a tradução: o digest declara que a tradução corresponde a esta versão da origem.
// Uso: node scripts/update-translation-digests.mjs [--check]   (--check só falha se algum digest estiver desatualizado)
import { readFile, readdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { parse } from 'yaml';
import { translationDigest } from './content.mjs';

const content = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../content');
const check = process.argv.includes('--check');
const filesBelow = async folder => (await Promise.all((await readdir(folder, { withFileTypes: true })).map(entry => entry.isDirectory() ? filesBelow(path.join(folder, entry.name)) : entry.name.endsWith('.md') ? [path.join(folder, entry.name)] : []))).flat();
const front = text => /^---\r?\n([\s\S]*?)\r?\n---/.exec(text)[1];

const portuguese = new Map();
for (const file of await filesBelow(path.join(content, 'pt-PT'))) {
  const text = await readFile(file, 'utf8');
  portuguese.set(parse(front(text)).id, { text, meta: parse(front(text)) });
}
let stale = 0;
for (const file of await filesBelow(path.join(content, 'en'))) {
  const text = await readFile(file, 'utf8');
  const meta = parse(front(text));
  if (!meta.translation_source) continue;
  const source = portuguese.get(meta.translation_source.id);
  if (!source) throw new Error(`${path.basename(file)}: origem PT-PT em falta (${meta.translation_source.id})`);
  const expected = { id: meta.id, locale: 'pt-PT', sha256: translationDigest(source.text), product_version: source.meta.product_version };
  if (meta.translation_source.sha256 === expected.sha256 && meta.translation_source.product_version === expected.product_version) continue;
  stale++;
  if (check) { console.log(`desatualizado: ${path.relative(content, file)}`); continue; }
  const updated = text.replace(/^translation_source:.*$/m, `translation_source: ${JSON.stringify(expected)}`);
  await writeFile(file, updated, 'utf8');
  console.log(`atualizado: ${path.relative(content, file)}`);
}
if (check && stale) process.exitCode = 1;
console.log(stale ? `${stale} tradução(ões) ${check ? 'desatualizada(s)' : 'atualizada(s)'}.` : 'Todas as traduções estão em dia.');
