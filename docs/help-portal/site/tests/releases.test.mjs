// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { parseReleaseCatalog, publicReleases, verifyPublishedRelease } from '../scripts/releases.mjs';

const translated = reviewed => ({ status: 'published', reviewed, title: 'Release title', description: 'Release summary', changes: { added: [], changed: [], fixed: [], security: [], deprecated: [], removed: [] }, knownIssues: [], limitations: [], breakingChanges: [], updateInstructions: 'Use the official download and verify its SHA-256.' });
const release = overrides => ({ id: 'PVR-DESKTOP-0001', product: 'Desktop', version: '0.5.3-beta.1', tag: 'v0.5.3-beta.1', publishedAt: '2026-10-22T13:00:36Z', status: 'prerelease', platforms: ['Windows x64'], releaseUrl: 'https://github.com/Rnarciso15/PocketVault-Downloads/releases/tag/v0.5.3-beta.1', evidence: ['https://github.com/Rnarciso15/PocketVault-Downloads/releases/tag/v0.5.3-beta.1'], assets: [{ name: 'PocketVaultSetup.exe', url: 'https://github.com/Rnarciso15/PocketVault-Downloads/releases/download/v0.5.3-beta.1/PocketVaultSetup.exe', sha256: '9cf3797dc8779f298b9552b0631879a6bd160515f433b2241327861b9888de9c' }], locales: { 'pt-PT': translated('2026-11-05'), en: translated('2026-11-05') }, ...overrides });

test('catalog rejects duplicate versions, invalid dates, secrets, and incomplete translations', () => {
  const entry = release();
  assert.doesNotThrow(() => parseReleaseCatalog(JSON.stringify({ releases: [entry] })));
  assert.throws(() => parseReleaseCatalog(JSON.stringify({ releases: [entry, { ...entry, id: 'PVR-DESKTOP-0002' }] })), /duplicada/);
  assert.throws(() => parseReleaseCatalog(JSON.stringify({ releases: [{ ...entry, publishedAt: '2026-02-30T00:00:00Z' }] })), /data UTC inválida/);
  assert.throws(() => parseReleaseCatalog(JSON.stringify({ releases: [{ ...entry, locales: { ...entry.locales, en: { ...entry.locales.en, title: 'sk_' + 'live_' + '1234567890'.repeat(2) } } }] })), /segredo/);
  assert.throws(() => parseReleaseCatalog(JSON.stringify({ releases: [{ ...entry, locales: { ...entry.locales, en: { ...entry.locales.en, status: 'draft' } } }] })), /não aprovada/);
});

test('draft releases never enter public output', () => {
  assert.deepEqual(publicReleases({ releases: [release({ id: 'PVR-DESKTOP-DRAFT', status: 'draft' }), release()] }).map(item => item.id), ['PVR-DESKTOP-0001']);
});

test('published release must match the official tag, date, prerelease state, and asset digest', async () => {
  const expected = release();
  const validFetch = async () => ({ ok: true, json: async () => ({ draft: false, published_at: expected.publishedAt, html_url: expected.releaseUrl, tag_name: expected.tag, prerelease: true, assets: [{ name: expected.assets[0].name, browser_download_url: expected.assets[0].url, digest: `sha256:${expected.assets[0].sha256}` }] }) });
  assert.equal(await verifyPublishedRelease(expected, validFetch), true);
  await assert.rejects(() => verifyPublishedRelease(expected, async () => ({ ok: true, json: async () => ({ draft: false, published_at: expected.publishedAt, html_url: expected.releaseUrl, tag_name: expected.tag, prerelease: true, assets: [] }) })), /digest não corresponde/);
});
