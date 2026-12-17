// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseReleaseCatalog, verifyReleaseCatalog } from './releases.mjs';

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const catalog = parseReleaseCatalog(await readFile(path.resolve(site, '../../releases/catalog.yml'), 'utf8'));
await verifyReleaseCatalog(catalog);
console.log(`Validada(s) ${catalog.releases.filter(item => item.status !== 'draft').length} release(s) publicada(s).`);
