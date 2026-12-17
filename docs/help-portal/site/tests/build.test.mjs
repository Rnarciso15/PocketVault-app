// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createServer } from 'node:http';
import { createHash } from 'node:crypto';
import { readFile, readdir } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import puppeteer from 'puppeteer';

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const generated = name => path.join(site, name);
async function filesBelow(folder) {
  const result = [];
  for (const entry of await readdir(folder, { withFileTypes: true })) {
    const full = path.join(folder, entry.name);
    if (entry.isDirectory()) result.push(...await filesBelow(full)); else result.push(full);
  }
  return result;
}
const build = preview => execFileSync(process.execPath, ['scripts/build-site.mjs', '--skip-release-check', ...(preview ? ['--preview'] : [])], { cwd: site, stdio: 'pipe' });

test('production contains both approved languages, localized routes, release history, and no drafts', async () => {
  build(false);
  const root = generated('.generated-production');
  const files = await filesBelow(root);
  const all = (await Promise.all(files.map(file => readFile(file, 'utf8').catch(() => '')))).join('\n');
  const manifest = JSON.parse(await readFile(path.join(root, 'release-manifest.json'), 'utf8'));
  assert.equal(manifest.artifact, 'PocketVault Help Center');
  assert.deepEqual(await readFile(path.join(root, 'linkedin-in.png')),
    await readFile(path.resolve(site, '../../../branding/social/linkedin-in.png')));
  assert.ok(['candidate', 'published'].includes(manifest.status));
  assert.match(manifest.version, /^help-\d{4}-\d{2}-\d{2}-[0-9a-f]{8}$/);
  assert.match(manifest.source.revision, /^[0-9a-f]{40}$/);
  assert.match(manifest.buildId, /^\d{14}-[0-9a-f]{8}$/);
  assert.equal(manifest.totals.files, manifest.payloadFiles.length);
  assert.ok(manifest.serverStructure.includes('release-manifest.json'));
  assert.equal(manifest.payloadFiles.length, files.length - 1);
  for (const item of manifest.payloadFiles) {
    const content = await readFile(path.join(root, item.path));
    assert.equal(createHash('sha256').update(content).digest('hex'), item.sha256);
  }
  const ptSearch = JSON.parse(await readFile(path.join(root, 'pt-PT/search-index.json'), 'utf8'));
  const enSearch = JSON.parse(await readFile(path.join(root, 'en/search-index.json'), 'utf8'));
  const ptSlugs = ptSearch.map(item => item.slug);
  const enSlugs = enSearch.map(item => item.slug);
  for (const slug of ['comecar/o-que-e-pocketvault', 'comecar/criar-cofre-de-teste', 'seguranca/kit-de-recuperacao', 'cofre-local/guardar-copiar-e-editar-passwords']) assert.ok(ptSlugs.includes(slug), slug);
  for (const slug of ['comecar/o-que-e-um-beta', 'comecar/convites-contas-e-dispositivos', 'comecar/sobre-o-projeto-academico', 'comecar/usar-pastas-e-notas']) assert.ok(!ptSlugs.includes(slug), slug);
  assert.ok(enSlugs.includes('getting-started/what-is-pocketvault'));
  assert.match(await readFile(path.join(root, 'robots.txt'), 'utf8'), /Allow: \/\nSitemap:/);
  const sitemap = await readFile(path.join(root, 'sitemap.xml'), 'utf8');
  assert.match(sitemap, /hreflang="pt-PT"/);
  assert.match(sitemap, /hreflang="en"/);
  assert.match(sitemap, /\/pt-PT\/versoes\/0\.5\.3-beta\.1\//);
  assert.match(sitemap, /\/en\/releases\/0\.5\.3-beta\.1\//);
  assert.equal((sitemap.match(/<loc>/g) ?? []).length, new Set([...sitemap.matchAll(/<loc>(.*?)<\/loc>/g)].map(match => match[1])).size);
  assert.doesNotMatch(sitemap, /o-que-e-um-beta|convites-contas-e-dispositivos|sobre-o-projeto-academico|usar-pastas-e-notas/);
  assert.match(all, /0\.5\.3-beta\.1/);
  assert.doesNotMatch(await readFile(path.join(root, 'pt-PT/index.html'), 'utf8'), /em preparação|versão académica/);
  assert.doesNotMatch(await readFile(path.join(root, 'en/index.html'), 'utf8'), /being prepared|academic version/);
  assert.match(all, /Pré-lançamento histórico|Historical prerelease/);
  assert.doesNotMatch(all, /O que é um beta e o que esperar|Convites, contas e dispositivos/);
  const ptPage = await readFile(path.join(root, 'pt-PT/comecar/o-que-e-pocketvault/index.html'), 'utf8');
  const enPage = await readFile(path.join(root, 'en/getting-started/what-is-pocketvault/index.html'), 'utf8');
  assert.match(ptPage, /<html lang="pt-PT">/);
  assert.match(ptPage, /rel="canonical" href="https:\/\/help\.pocketvault\.pt\/pt-PT\/comecar\/o-que-e-pocketvault\//);
  assert.match(ptPage, /hreflang="en" href="https:\/\/help\.pocketvault\.pt\/en\/getting-started\/what-is-pocketvault\//);
  assert.match(enPage, /<html lang="en">/);
  assert.match(ptPage, /Instala o PocketVault pela <a href="https:\/\/apps\.microsoft\.com\/detail\/9P9BGVMS9VXL">Microsoft Store<\/a>/);
  assert.doesNotMatch(ptPage, /beta histórica|em preparação/);
  assert.match(enPage, /Install PocketVault from the <a href="https:\/\/apps\.microsoft\.com\/detail\/9P9BGVMS9VXL">Microsoft Store<\/a>/);
  assert.doesNotMatch(enPage, /historical beta|in preparation/);
  assert.match(ptPage, /href="https:\/\/www\.pocketvault\.pt\/#lancamento">Descarregar para Windows<\/a>/);
  assert.match(enPage, /href="https:\/\/www\.pocketvault\.pt\/en\/#lancamento">Download for Windows<\/a>/);
  assert.doesNotMatch(ptPage, /Experimentar a beta/);
  assert.doesNotMatch(enPage, /Try the beta/);
  assert.match(enPage, /aria-label="PT — Português \(Portugal\)"/);
  assert.match(ptPage, /aria-label="EN — English"/);
  assert.match(enPage, /hreflang="pt-PT" href="https:\/\/help\.pocketvault\.pt\/pt-PT\/comecar\/o-que-e-pocketvault\//);
  assert.match(enPage, /href="\/pt-PT\/comecar\/o-que-e-pocketvault\/"/);
  assert.match(enPage, /Getting started/);
  assert.doesNotMatch(enPage, /Centro de ajuda|Pesquisar artigos|Todos os artigos/);
  assert.match(await readFile(path.join(root, 'pt-PT/versoes/index.html'), 'utf8'), /Novidades e versões/);
  assert.match(await readFile(path.join(root, 'en/releases/index.html'), 'utf8'), /What's New & Releases/);
  const detail = await readFile(path.join(root, 'en/releases/0.5.3-beta.1/index.html'), 'utf8');
  assert.match(detail, /9cf3797dc8779f298b9552b0631879a6bd160515f433b2241327861b9888de9c/);
  assert.match(detail, /not a stable commercial release/);
  assert.match(detail, /PocketVaultSetup\.exe/);
  assert.match(detail, /href="https:\/\/github\.com\/Rnarciso15\/PocketVault-Downloads\/releases\/tag\/v0\.5\.3-beta\.1"/);
  assert.doesNotMatch(detail, /0\.4\.14-alpha/);
  const legacy = await readFile(path.join(root, 'comecar/o-que-e-pocketvault/index.html'), 'utf8');
  assert.match(legacy, /rel="canonical" href="https:\/\/help\.pocketvault\.pt\/pt-PT\/comecar\/o-que-e-pocketvault\//);
  assert.match(await readFile(path.join(root, 'llms-en.txt'), 'utf8'), /\[PocketVault Desktop 0\.5\.3 beta\.1/);
  assert.match(await readFile(path.join(root, 'en/index.md'), 'utf8'), /0\.5\.3-beta\.1/);
  assert.match(all, /Content-Security-Policy/);
  assert.doesNotMatch(all, /unsafe-inline|unsafe-eval/);
});

test('preview includes drafts only in noindex outputs and localized 404 pages', async () => {
  build(true);
  const root = generated('.generated-preview');
  const files = await filesBelow(root);
  const all = (await Promise.all(files.map(file => readFile(file, 'utf8').catch(() => '')))).join('\n');
  assert.equal(files.some(file => path.basename(file) === 'release-manifest.json'), false);
  const ptDraft = await readFile(path.join(root, 'pt-PT/seguranca/seguranca-e-limites/index.html'), 'utf8');
  assert.match(ptDraft, /Pré-visualização local · inclui rascunhos/);
  assert.match(ptDraft, /Rascunho — não publicado/);
  const languageSwitches = [...ptDraft.matchAll(/<nav class="language-switch"[^>]*>[\s\S]*?<\/nav>/g)].map(match => match[0]);
  // O rodapé oficial do Design System é igual ao da landing e já não repete o seletor de idioma: fica só o da barra superior.
  assert.equal(languageSwitches.length, 1);
  for (const languageSwitch of languageSwitches) {
    assert.match(languageSwitch, /<span role="link" lang="en" aria-disabled="true"/);
    assert.doesNotMatch(languageSwitch, /href="\/en\//);
  }
  assert.match(ptDraft, /noindex,nofollow/);
  assert.match(await readFile(path.join(root, 'en/404.html'), 'utf8'), /We could not find this page/);
  assert.match(await readFile(path.join(root, 'robots.txt'), 'utf8'), /Disallow: \/\n/);
  assert.match(await readFile(path.join(root, 'web.config'), 'utf8'), /noindex, nofollow/);
  assert.match(all, /PVH-ARTICLE-0003-en-[^" ]+\.svg|PVH-ARTICLE-0003-pt-PT-[^" ]+\.svg/);
  const html = (await Promise.all(files.filter(file => file.endsWith('.html')).map(file => readFile(file, 'utf8')))).join('\n');
  assert.doesNotMatch(html, /<script(?![^>]+src=)|<style|\son[a-z]+=/i);
});

test('localized shell and scripts keep UI external and release filters searchable', async () => {
  const root = generated('.generated-preview');
  const page = await readFile(path.join(root, 'en/releases/index.html'), 'utf8');
  assert.match(page, /<label for="release-platform">Filter by platform<select/);
  assert.match(page, /<label for="release-search">Search releases<input/);
  assert.match(page, /language-switch/);
  assert.match(page, /href="\/pt-PT\/versoes\/"/);
  assert.doesNotMatch(page, /<script(?![^>]+src=)|<style|\son[a-z]+=/i);
  const script = await readFile(path.join(root, 'en/assets/main.js'), 'utf8');
  assert.match(script, /fetch\(`\$\{localeRoot\}\/search-index\.json`/);
  assert.match(script, /data-release-search/);
  assert.match(script, /Could not copy the link/);
  const css = await readFile(path.join(root, 'en/assets/styles.css'), 'utf8');
  assert.match(css, /\.language-switch/);
  assert.match(css, /@media\(max-width:700px\)[\s\S]*?\.language-switch a,\.language-switch span\{min-width:44px;min-height:44px/);
  assert.match(css, /\.release-filters/);
  assert.doesNotMatch(css, /prefers-color-scheme|data-theme/);
});

test('English search, language switch, and localized 404 work in the browser', async () => {
  const root = generated('.generated-preview');
  const server = createServer(async (request, response) => {
    const relative = decodeURIComponent(new URL(request.url, 'http://localhost').pathname).replace(/^\/+/, '');
    let file = path.resolve(root, relative || 'index.html');
    if (!file.startsWith(`${root}${path.sep}`) && file !== path.join(root, 'index.html')) { response.writeHead(400).end(); return; }
    let body;
    try { body = await readFile(file); }
    catch {
      try { body = await readFile(path.join(file, 'index.html')); file = path.join(file, 'index.html'); }
      catch { body = await readFile(path.join(root, '404.html')); file = path.join(root, '404.html'); response.statusCode = 404; }
    }
    const types = { '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.json': 'application/json; charset=utf-8', '.png': 'image/png', '.webp': 'image/webp', '.svg': 'image/svg+xml' };
    response.setHeader('Content-Type', types[path.extname(file)] ?? 'application/octet-stream');
    response.setHeader('Content-Security-Policy', "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'");
    response.setHeader('X-Robots-Tag', 'noindex, nofollow');
    response.end(body);
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const address = server.address();
  const browser = await puppeteer.launch({ headless: true, executablePath: process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe', args: ['--disable-gpu'] });
  try {
    const page = await browser.newPage();
    const pageErrors = [];
    page.on('pageerror', error => pageErrors.push(error.message));
    const home = await page.goto(`http://127.0.0.1:${address.port}/en/`, { waitUntil: 'networkidle0' });
    assert.equal(home.status(), 200);
    assert.equal(await page.$eval('html', element => element.lang), 'en');
    const searchRequests = [];
    await page.setRequestInterception(true);
    const interceptSearch = request => {
      if (new URL(request.url()).pathname === '/en/search-index.json') searchRequests.push(request);
      else request.continue();
    };
    page.on('request', interceptSearch);
    await page.$eval('#search', input => {
      input.value = 'PocketVault'; input.dispatchEvent(new Event('input'));
      input.value = 'no-synthetic-match'; input.dispatchEvent(new Event('input'));
    });
    await page.waitForFunction(() => document.querySelector('.search-results:not([hidden])')?.textContent.includes('Searching'));
    await new Promise(resolve => setTimeout(resolve, 100));
    const searchIndex = await readFile(path.join(root, 'en/search-index.json'), 'utf8');
    for (const request of searchRequests) await request.respond({ status: 200, contentType: 'application/json', body: searchIndex });
    await page.waitForFunction(() => document.querySelector('.search-results:not([hidden])')?.textContent.includes('No results'));
    assert.equal(searchRequests.length, 1, 'concurrent queries share one index request');
    page.off('request', interceptSearch);
    await page.setRequestInterception(false);
    await page.$eval('#search', input => { input.value = ''; });
    await page.type('#search', 'PocketVault');
    await page.waitForSelector('.search-results:not([hidden]) a', { timeout: 3000 });
    assert.ok(await page.$$eval('.search-results:not([hidden]) a', links => links.length));
    await page.setViewport({ width: 320, height: 740 });
    const mobileControls = await page.$$eval('.topbar .menu-button,.topbar .brand,.topbar .language-switch>*,.topbar .search-toggle', elements => elements.map(element => {
      const { left, right, width, height } = element.getBoundingClientRect();
      return { name: element.getAttribute('aria-label') || element.textContent.trim(), left, right, width, height };
    }));
    for (const control of mobileControls) {
      assert.ok(control.width >= 44 && control.height >= 44, `${control.name} touch target is ${control.width}px × ${control.height}px`);
      assert.ok(control.left >= 0 && control.right <= 320, `${control.name} exceeds the 320px viewport`);
    }
    const mobileWidth = await page.evaluate(() => ({ document: document.documentElement.scrollWidth, window: innerWidth }));
    assert.ok(mobileWidth.document <= mobileWidth.window, `document scroll width ${mobileWidth.document}px exceeds viewport ${mobileWidth.window}px`);
    const heroSearchBounds = await page.$eval('.hero-search', element => ({ left: element.getBoundingClientRect().left, right: element.getBoundingClientRect().right }));
    assert.ok(heroSearchBounds.left >= 0 && heroSearchBounds.right <= 320, `hero search bounds ${heroSearchBounds.left}px–${heroSearchBounds.right}px exceed viewport`);
    const heroInputBounds = await page.$eval('[data-hero-search]', input => ({ left: input.getBoundingClientRect().left, right: input.getBoundingClientRect().right }));
    assert.ok(heroInputBounds.left >= 0 && heroInputBounds.right <= 320, `hero search input bounds ${heroInputBounds.left}px–${heroInputBounds.right}px exceed viewport`);
    await page.click('.pv-consent__close'); // o banner de cookies fixo cobriria o fim da lista; este teste é só da pesquisa
    await page.type('[data-hero-search]', 'PocketVault');
    await page.waitForSelector('.hero-search .search-results a');
    // O painel pode ficar abaixo da dobra; medir fora do viewport não demonstra corte por um ancestral.
    await page.$eval('.hero-search .search-results', panel => panel.scrollIntoView({ block: 'center', behavior: 'instant' }));
    const visibleResults = await page.$eval('.hero-search .search-results', panel => {
      const box = panel.getBoundingClientRect();
      return [box.top + 4, box.bottom - 4].every(y => panel.contains(document.elementFromPoint(box.left + box.width / 2, y)));
    });
    assert.equal(visibleResults, true, 'mobile hero does not clip search results');
    for (const width of [390, 768, 1280]) {
      await page.setViewport({ width, height: 900 });
      const layout = await page.evaluate(() => {
        const rect = document.querySelector('.hero-search').getBoundingClientRect();
        const input = document.querySelector('[data-hero-search]').getBoundingClientRect();
        return { document: document.documentElement.scrollWidth, viewport: innerWidth, left: rect.left, right: rect.right, inputLeft: input.left, inputRight: input.right };
      });
      assert.ok(layout.document <= width, `${width}px viewport has horizontal overflow: ${layout.document}px`);
      assert.ok(layout.left >= 0 && layout.right <= width, `${width}px hero search clipped: ${layout.left}px–${layout.right}px`);
      assert.ok(layout.inputLeft >= 0 && layout.inputRight <= width, `${width}px hero search input clipped: ${layout.inputLeft}px–${layout.inputRight}px`);
    }
    await page.setViewport({ width: 1280, height: 900 });
    await page.goto(`http://127.0.0.1:${address.port}/en/getting-started/what-is-pocketvault/`, { waitUntil: 'networkidle0' });
    assert.equal(await page.$eval('.language-switch a', element => element.getAttribute('href')), '/pt-PT/comecar/o-que-e-pocketvault/');
    const missing = await page.goto(`http://127.0.0.1:${address.port}/en/not-a-real-page/`, { waitUntil: 'networkidle0' });
    await page.waitForFunction(() => document.documentElement.lang === 'en' && document.querySelector('h1')?.textContent.includes('could not find'));
    assert.equal(missing.status(), 404);
    await page.setViewport({ width: 390, height: 844 });
    await page.click('.menu-button');
    assert.equal(await page.$eval('#sidebar', element => element.classList.contains('open')), true);
    await page.keyboard.press('Escape');
    assert.equal(await page.$eval('#sidebar', element => element.classList.contains('open')), false);
    assert.equal(pageErrors.length, 0, pageErrors.join('\n'));
    assert.doesNotMatch(missing.headers()['content-security-policy'], /unsafe-inline|unsafe-eval/);
  } finally {
    await browser.close();
    await new Promise((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
  }
});
