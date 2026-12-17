// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { parse } from 'yaml';

const releaseTypes = new Set(['Desktop', 'Web', 'Extension', 'Help Center']);
const releaseStates = new Set(['draft', 'prerelease', 'stable']);
const changeTypes = ['added', 'changed', 'fixed', 'security', 'deprecated', 'removed'];
const semver = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$/;

const fail = message => { throw new Error(`Release catalog: ${message}`); };
const isDate = value => typeof value === 'string' && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$/.test(value) && !Number.isNaN(Date.parse(value)) && new Date(value).toISOString().replace('.000Z', 'Z') === value;
const isHttps = value => { try { return new URL(value).protocol === 'https:'; } catch { return false; } };

export function parseReleaseCatalog(source) {
  const catalog = parse(source);
  validateReleaseCatalog(catalog);
  return catalog;
}

export function validateReleaseCatalog(catalog) {
  if (!Array.isArray(catalog?.releases)) fail('campo releases inválido');
  const ids = new Set();
  const products = new Set();
  const tags = new Set();
  const secretPattern = /-----BEGIN [A-Z ]*PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9_]{30,}|sk_(?:live|proj)_[A-Za-z0-9]{20,}/;
  for (const entry of catalog.releases) {
    if (!entry || typeof entry !== 'object') fail('registo inválido');
    if (typeof entry.id !== 'string' || !/^PVR-[A-Z0-9-]+$/.test(entry.id) || ids.has(entry.id)) fail(`ID inválido ou repetido: ${entry.id}`);
    if (!releaseTypes.has(entry.product) || !releaseStates.has(entry.status)) fail(`${entry.id}: produto ou estado inválido`);
    ids.add(entry.id);
    if (secretPattern.test(JSON.stringify(entry))) fail(`${entry.id}: possível segredo no registo`);
    if (entry.status === 'draft') continue;
    if (!semver.test(entry.version) || !isDate(entry.publishedAt)) fail(`${entry.id}: versão SemVer ou data UTC inválida`);
    const productVersion = `${entry.product}:${entry.version}`;
    if (products.has(productVersion) || tags.has(entry.tag)) fail(`${entry.id}: versão ou tag duplicada`);
    products.add(productVersion); tags.add(entry.tag);
    if (entry.tag !== `v${entry.version}` || !isHttps(entry.releaseUrl) || !entry.releaseUrl.includes('/releases/tag/')) fail(`${entry.id}: tag ou URL oficial inválida`);
    if (!Array.isArray(entry.evidence) || !entry.evidence.length || entry.evidence.some(url => !isHttps(url)) || !entry.evidence.includes(entry.releaseUrl)) fail(`${entry.id}: referências oficiais inválidas`);
    if (!Array.isArray(entry.platforms) || !entry.platforms.length || !Array.isArray(entry.assets) || !entry.assets.length) fail(`${entry.id}: plataformas e ativos são obrigatórios`);
    for (const asset of entry.assets) if (typeof asset.name !== 'string' || !isHttps(asset.url) || !/^[a-f0-9]{64}$/.test(asset.sha256)) fail(`${entry.id}: ativo ou SHA-256 inválido`);
    for (const locale of ['pt-PT', 'en']) {
      const text = entry.locales?.[locale];
      if (!text || text.status !== 'published' || !isDate(`${text.reviewed}T00:00:00Z`) || !text.title || !text.description) fail(`${entry.id}: tradução ${locale} incompleta ou não aprovada`);
      if (!changeTypes.every(type => Array.isArray(text.changes?.[type])) || !Array.isArray(text.knownIssues) || !Array.isArray(text.limitations) || !Array.isArray(text.breakingChanges) || !text.updateInstructions) fail(`${entry.id}: notas ${locale} incompletas`);
      if (secretPattern.test(JSON.stringify(text))) fail(`${entry.id}: possível segredo nas notas ${locale}`);
    }
  }
}

export function publicReleases(catalog) {
  return catalog.releases.filter(entry => entry.status !== 'draft').sort((a, b) => Date.parse(b.publishedAt) - Date.parse(a.publishedAt));
}

export async function verifyPublishedRelease(entry, fetchImpl = fetch) {
  if (entry.status === 'draft') return false;
  const apiUrl = `https://api.github.com/repos/Rnarciso15/PocketVault-Downloads/releases/tags/${encodeURIComponent(entry.tag)}`;
  let response;
  try { response = await fetchImpl(apiUrl, { headers: { accept: 'application/vnd.github+json', 'x-github-api-version': '2022-11-28' }, signal: AbortSignal.timeout(10000) }); }
  catch (error) { fail(`${entry.tag}: falha de rede (${error.name})`); }
  if (!response.ok) fail(`${entry.tag}: GitHub respondeu HTTP ${response.status}`);
  const release = await response.json();
  if (release.draft || !release.published_at || release.published_at !== entry.publishedAt || release.html_url !== entry.releaseUrl || release.tag_name !== entry.tag || release.prerelease !== (entry.status === 'prerelease')) fail(`${entry.tag}: metadados não correspondem à release publicada`);
  for (const expected of entry.assets) {
    const asset = release.assets?.find(candidate => candidate.name === expected.name);
    if (!asset || asset.browser_download_url !== expected.url || asset.digest !== `sha256:${expected.sha256}`) fail(`${entry.tag}: ativo/digest não corresponde: ${expected.name}`);
  }
  return true;
}

export async function verifyReleaseCatalog(catalog, fetchImpl = fetch) {
  for (const release of publicReleases(catalog)) await verifyPublishedRelease(release, fetchImpl);
}

export { changeTypes };
