// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { cp, mkdir, readdir, rm, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFile, execFileSync } from 'node:child_process';
import { promisify } from 'node:util';
import { createHash } from 'node:crypto';
import { locales } from './i18n.mjs';
import { parseReleaseCatalog, verifyReleaseCatalog } from './releases.mjs';

const exec = promisify(execFile);
const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repo = path.resolve(site, '../../..');
const preview = process.argv.includes('--preview');
const skipReleaseCheck = process.argv.includes('--skip-release-check');
const output = path.join(site, preview ? '.generated-preview' : '.generated-production');
const catalog = parseReleaseCatalog(await readFile(path.join(repo, 'docs/releases/catalog.yml'), 'utf8'));

if (!preview && !skipReleaseCheck) await verifyReleaseCatalog(catalog);
await rm(output, { recursive: true, force: true });
await mkdir(output, { recursive: true });
for (const locale of locales) {
  const localeOutput = path.join(output, locale);
  const args = [path.join(site, 'scripts/build.mjs'), '--locale', locale, '--output', localeOutput];
  if (preview) args.push('--preview');
  await exec(process.execPath, args, { cwd: site, windowsHide: true });
}

// Legacy unprefixed URLs remain aliases whose canonical URL is the PT-PT route.
const portuguese = path.join(output, 'pt-PT');
for (const name of await readdir(portuguese)) await cp(path.join(portuguese, name), path.join(output, name), { recursive: true });
await cp(path.join(output, 'en/llms.txt'), path.join(output, 'llms-en.txt'));
await cp(path.join(output, 'en/index.md'), path.join(output, 'index-en.md'));

if (!preview) {
  const payloadFiles = [];
  const collect = async folder => {
    for (const entry of await readdir(folder, { withFileTypes: true })) {
      const file = path.join(folder, entry.name);
      if (entry.isDirectory()) await collect(file);
      else if (entry.isFile() && path.relative(output, file) !== 'release-manifest.json') {
        const content = await readFile(file);
        payloadFiles.push({ path: path.relative(output, file).split(path.sep).join('/'), bytes: content.length, sha256: createHash('sha256').update(content).digest('hex') });
      }
    }
  };
  await collect(output);
  payloadFiles.sort((left, right) => left.path.localeCompare(right.path));
  const builtAt = new Date().toISOString();
  const git = args => execFileSync('git', args, { cwd: site, encoding: 'utf8', windowsHide: true }).trim();
  const revision = git(['rev-parse', 'HEAD']);
  const branch = git(['rev-parse', '--abbrev-ref', 'HEAD']);
  const clean = git(['status', '--porcelain', '--', '../../help-portal']) === '';
  // «published» só quando o pacote foi mesmo carregado e validado: build com HELP_PUBLICATION=published.
  const publication = process.env.HELP_PUBLICATION === 'published' ? 'published' : 'candidate';
  const desktop = catalog.releases.find(item => item.product === 'Desktop' && item.status !== 'draft');
  const serverStructure = (await readdir(output, { withFileTypes: true })).map(entry => `${entry.name}${entry.isDirectory() ? '/' : ''}`);
  serverStructure.push('release-manifest.json');
  const manifest = {
    artifact: 'PocketVault Help Center',
    version: `help-${builtAt.slice(0, 10)}-${revision.slice(0, 8)}`,
    buildId: `${builtAt.replace(/\D/g, '').slice(0, 14)}-${revision.slice(0, 8)}`,
    date: builtAt.slice(0, 10),
    builtAt,
    status: publication,
    source: { revision, branch, workingTreeClean: clean, note: 'A revisão git recupera o código e o conteúdo exatos deste pacote; payloadFiles lista o sha256 de cada ficheiro publicado.' },
    totals: { files: payloadFiles.length, bytes: payloadFiles.reduce((sum, file) => sum + file.bytes, 0) },
    productReference: desktop ? { desktop: desktop.version, platform: desktop.platforms.join(', '), release: desktop.releaseUrl, status: 'public beta/pre-release; not stable; unsigned' } : null,
    destination: { url: 'https://help.pocketvault.pt', published: publication === 'published', extraction: 'Extract archive contents into the existing site root; preserve host files and .well-known.' },
    serverStructure: serverStructure.sort(),
    payloadFiles,
    zipHash: 'See the adjacent .sha256 sidecar (not included in this ZIP to avoid self-reference).'
  };
  await writeFile(path.join(output, 'release-manifest.json'), `${JSON.stringify(manifest, null, 2)}\n`, 'utf8');
}

console.log(`Generated bilingual ${preview ? 'preview' : 'production'} site in ${path.relative(site, output)}`);
