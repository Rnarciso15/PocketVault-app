// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Banner de cookies e armazenamento local do Centro de Ajuda: saída do build e comportamento no browser.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import puppeteer from 'puppeteer';

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const root = path.join(site, '.generated-preview');
const KEY = 'pocketvault.consent';
execFileSync(process.execPath, ['scripts/build-site.mjs', '--skip-release-check', '--preview'], { cwd: site, stdio: 'pipe' });
const read = file => readFile(path.join(root, file), 'utf8');
const policy = /name="Content-Security-Policy" value="([^"]+)"/.exec(await read('web.config'))[1];

test('o build copia o módulo e o CSS partilhados, carrega-os em todas as páginas e traz a ligação no rodapé', async () => {
  for (const locale of ['pt-PT', 'en']) {
    const html = await read(`${locale}/index.html`);
    assert.match(html, new RegExp(`<script type="module" src="/${locale}/assets/consent\\.js"></script>`));
    const footer = /<footer class="site-footer">[\s\S]*?<\/footer>/.exec(html)[0];
    assert.equal((footer.match(/data-consent-open/g) ?? []).length, 1);
    assert.match(footer, locale === 'en' ? />Cookie preferences</ : />Preferências de cookies</);
    const wrapper = await read(`${locale}/assets/consent.js`);
    assert.match(wrapper, /from "\.\/consent-banner\.js"|from '\.\/consent-banner\.js'/);
    assert.match(await read(`${locale}/assets/consent-banner.js`), /export function mountConsent/);
    assert.match(await read(`${locale}/assets/styles.css`), /\.pv-consent\s*\{/);
  }
  assert.doesNotMatch(policy, /unsafe-|\*|https?:/);
});

function serve() {
  const server = createServer(async (request, response) => {
    const relative = decodeURIComponent(new URL(request.url, 'http://localhost').pathname).replace(/^\/+/, '');
    let file = path.resolve(root, relative || 'index.html');
    let body;
    try { body = await readFile(file); } catch { try { file = path.join(file, 'index.html'); body = await readFile(file); } catch { response.statusCode = 404; response.end(); return; } }
    const types = { '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.json': 'application/json', '.webp': 'image/webp', '.png': 'image/png', '.svg': 'image/svg+xml' };
    response.setHeader('Content-Type', types[path.extname(file)] ?? 'application/octet-stream');
    response.setHeader('Content-Security-Policy', policy);
    response.end(body);
  });
  return new Promise(resolve => server.listen(0, '127.0.0.1', () => resolve(server)));
}

const open = (page, base, url) => page.goto(`${base}${url}`, { waitUntil: 'networkidle0' });
const banner = page => page.$('.pv-consent:not([hidden])');
const stored = page => page.evaluate(key => localStorage.getItem(key), KEY);

test('banner no browser: escolha, reabertura, teclado, 320 px, sem rede nem violações de CSP', async () => {
  const server = await serve();
  const base = `http://127.0.0.1:${server.address().port}`;
  const browser = await puppeteer.launch({ headless: true, executablePath: process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe', args: ['--disable-gpu'] });
  try {
    const context = await browser.createBrowserContext();
    const page = await context.newPage();
    const external = [];
    const problems = [];
    page.on('request', request => { if (!request.url().startsWith(base) && !request.url().startsWith('data:')) external.push(request.url()); });
    page.on('console', message => { if (/Content Security Policy|Refused to/i.test(message.text())) problems.push(message.text()); });
    page.on('pageerror', error => problems.push(error.message));

    await open(page, base, '/pt-PT/');
    assert.ok(await banner(page), 'o banner aparece na primeira visita');
    assert.equal(await stored(page), null, 'nada é guardado antes de uma escolha');
    const dialog = await page.$eval('.pv-consent', element => ({ role: element.getAttribute('role'), modal: element.getAttribute('aria-modal'), name: document.getElementById(element.getAttribute('aria-labelledby')).textContent }));
    assert.deepEqual(dialog, { role: 'dialog', modal: 'false', name: 'Cookies e armazenamento local' });

    const [accept, decline] = await Promise.all([page.$eval('[data-consent-choice=accepted]', e => { const r = e.getBoundingClientRect(); const s = getComputedStyle(e); return [r.width, r.height, s.backgroundColor, s.color, s.fontWeight]; }),
      page.$eval('[data-consent-choice=declined]', e => { const r = e.getBoundingClientRect(); const s = getComputedStyle(e); return [r.width, r.height, s.backgroundColor, s.color, s.fontWeight]; })]);
    assert.deepEqual(accept, decline, 'Aceitar e Recusar têm o mesmo destaque');
    assert.ok(accept[1] >= 44 && accept[0] >= 44);
    assert.equal(await page.$eval('.pv-consent__button', e => e.textContent), 'Aceitar');

    await page.keyboard.press('Escape');
    assert.ok(await banner(page), 'Esc sem foco no banner não o fecha nem decide');
    await page.focus('[data-consent-choice=accepted]');
    await page.keyboard.press('Escape');
    assert.equal(await banner(page), null, 'Esc dentro do banner fecha-o');
    assert.equal(await stored(page), null, 'Esc nunca consente');

    await page.reload({ waitUntil: 'networkidle0' });
    assert.ok(await banner(page), 'adiar não é uma escolha: volta na página seguinte');
    await page.click('[data-consent-choice=declined]');
    assert.equal(await banner(page), null);
    const declined = JSON.parse(await stored(page));
    assert.equal(declined.choice, 'declined');
    assert.equal(declined.textVersion, '2026-11-11');
    assert.match(declined.at, /^\d{4}-\d\d-\d\dT/);
    assert.equal(await page.$eval('.pv-consent__status', e => e.textContent), 'Preferências guardadas: facultativos recusados.');

    await page.reload({ waitUntil: 'networkidle0' });
    assert.equal(await banner(page), null, 'a escolha guardada não volta a perguntar');

    await page.click('[data-consent-open]');
    assert.ok(await banner(page));
    assert.equal(await page.evaluate(() => document.activeElement.classList.contains('pv-consent')), true, 'o foco vai para o diálogo');
    assert.equal(await page.$eval('.pv-consent__details', e => e.open), true);
    assert.match(await page.$eval('.pv-consent__current', e => e.textContent), /Escolha atual: facultativos recusados/);
    await page.keyboard.press('Escape');
    assert.equal(await banner(page), null);
    assert.equal(await page.evaluate(() => document.activeElement.hasAttribute('data-consent-open')), true, 'o foco volta à ligação do rodapé');
    assert.equal(JSON.parse(await stored(page)).choice, 'declined', 'Esc não altera a escolha');

    await page.click('[data-consent-open]');
    await page.click('[data-consent-choice=accepted]');
    assert.equal(JSON.parse(await stored(page)).choice, 'accepted');

    await page.evaluate(key => localStorage.removeItem(key), KEY);
    await page.setViewport({ width: 320, height: 568 });
    await page.reload({ waitUntil: 'networkidle0' });
    assert.ok(await banner(page));
    const fit = await page.evaluate(() => {
      const rect = document.querySelector('.pv-consent').getBoundingClientRect();
      const buttons = [...document.querySelectorAll('.pv-consent button')].map(e => { const r = e.getBoundingClientRect(); return [r.width, r.height, r.left, r.right]; });
      return { scrollWidth: document.documentElement.scrollWidth, left: rect.left, right: rect.right, height: rect.height, buttons };
    });
    assert.ok(fit.scrollWidth <= 320, `scroll horizontal a 320 px: ${fit.scrollWidth}`);
    assert.ok(fit.left >= 0 && fit.right <= 320 && fit.height <= 568 * 0.7 + 1);
    for (const [w, h, left, right] of fit.buttons) assert.ok(w >= 44 && h >= 44 && left >= 0 && right <= 320);
    await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
    const lastVisible = await page.evaluate(() => { const footer = document.querySelector('.site-footer').getBoundingClientRect(); const dialog = document.querySelector('.pv-consent').getBoundingClientRect(); return footer.bottom <= dialog.top + 1; });
    assert.ok(lastVisible, 'o fim da página fica acima do banner');

    await page.emulateMediaFeatures([{ name: 'forced-colors', value: 'active' }, { name: 'prefers-reduced-motion', value: 'reduce' }]);
    const forced = await page.$eval('.pv-consent', e => { const s = getComputedStyle(e); return { border: s.borderTopStyle, width: s.borderTopWidth, animation: s.animationName }; });
    assert.equal(forced.border, 'solid');
    assert.equal(forced.animation, 'none');

    await page.evaluate(key => localStorage.removeItem(key), KEY);
    await page.emulateMediaFeatures([]);
    await open(page, base, '/en/');
    assert.equal(await page.$eval('.pv-consent__title', e => e.textContent), 'Cookies and local storage');
    assert.deepEqual(await page.$$eval('.pv-consent__button', items => items.map(e => e.textContent)), ['Accept', 'Reject']);
    assert.deepEqual(external, [], 'nenhum pedido a origens externas');
    assert.deepEqual(problems, [], 'sem violações de CSP nem erros');
  } finally {
    await browser.close();
    server.close();
  }
});

test('sem armazenamento disponível o banner funciona e a escolha vale só nesta página', async () => {
  const server = await serve();
  const base = `http://127.0.0.1:${server.address().port}`;
  const browser = await puppeteer.launch({ headless: true, executablePath: process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe', args: ['--disable-gpu'] });
  try {
    const page = await (await browser.createBrowserContext()).newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.evaluateOnNewDocument(() => { Object.defineProperty(window, 'localStorage', { get() { throw new DOMException('bloqueado', 'SecurityError'); } }); });
    await open(page, base, '/pt-PT/');
    assert.ok(await banner(page));
    await page.click('[data-consent-choice=declined]');
    assert.equal(await banner(page), null);
    assert.match(await page.$eval('.pv-consent__status', e => e.textContent), /(vale só nesta página|válida apenas nesta página)/);
    await page.click('[data-consent-open]');
    assert.match(await page.$eval('.pv-consent__current', e => e.textContent), /facultativos recusados/);
    assert.deepEqual(errors, []);
  } finally {
    await browser.close();
    server.close();
  }
});
