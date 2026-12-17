// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Botões «Copiar ligação» e «Copiar Markdown»: o conteúdo copiado é verificado, não só a mensagem de sucesso.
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
execFileSync(process.execPath, ['scripts/build-site.mjs', '--skip-release-check', '--preview'], { cwd: site, stdio: 'pipe' });
const policy = /name="Content-Security-Policy" value="([^"]+)"/.exec(await readFile(path.join(root, 'web.config'), 'utf8'))[1];

function serve() {
  const server = createServer(async (request, response) => {
    const relative = decodeURIComponent(new URL(request.url, 'http://localhost').pathname).replace(/^\/+/, '');
    let file = path.resolve(root, relative || 'index.html');
    let body;
    try { body = await readFile(file); } catch { try { file = path.join(file, 'index.html'); body = await readFile(file); } catch { response.statusCode = 404; response.end(); return; } }
    const types = { '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.md': 'text/markdown; charset=utf-8', '.json': 'application/json' };
    response.setHeader('Content-Type', types[path.extname(file)] ?? 'application/octet-stream');
    response.setHeader('Content-Security-Policy', policy);
    response.end(body);
  });
  return new Promise(resolve => server.listen(0, '127.0.0.1', () => resolve(server)));
}

const cases = [
  ['pt-PT', '/pt-PT/cofre-local/atalhos-de-teclado/', 'Ligação copiada.', 'Markdown copiado.', 'Não foi possível copiar a ligação neste contexto.', 'Não foi possível copiar o Markdown.'],
  ['en', null, 'Link copied.', 'Markdown copied.', 'Could not copy the link in this context.', 'Could not copy the Markdown.']
];

test('botões de cópia: conteúdo na área de transferência, feedback e erros separados, PT e EN', async () => {
  const server = await serve();
  const base = `http://127.0.0.1:${server.address().port}`;
  const browser = await puppeteer.launch({ headless: true, executablePath: process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe', args: ['--disable-gpu'] });
  try {
    for (const [locale, fixed, linkOk, mdOk, linkFail, mdFail] of cases) {
      let url = fixed;
      if (!url) {
        const slug = (await readFile(path.join(root, 'pt-PT/cofre-local/atalhos-de-teclado/index.html'), 'utf8')).match(/hreflang="en" href="[^"]*?(\/en\/[^"]+)"/)?.[1];
        url = slug ?? '/en/';
      }
      const page = await (await browser.createBrowserContext()).newPage();
      const problems = [];
      page.on('pageerror', error => problems.push(error.message));
      page.on('console', message => { if (/Content Security Policy|Refused to/i.test(message.text())) problems.push(message.text()); });
      await page.evaluateOnNewDocument(() => {
        window.__copied = [];
        Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async value => { await new Promise(r => setTimeout(r, 20)); window.__copied.push(value); } } });
      });
      await page.goto(`${base}${url}`, { waitUntil: 'networkidle0' });
      await page.evaluate(() => document.querySelector('[data-consent-choice=declined]')?.click());
      if (!(await page.$('[data-copy-link]'))) { await page.close(); continue; }
      const live = async expected => { await page.waitForFunction(text => document.querySelector('#live-status')?.textContent === text, {}, expected); return expected; };

      await page.click('[data-copy-link]');
      await page.waitForFunction(() => window.__copied.length === 1);
      assert.equal(await page.evaluate(() => window.__copied[0]), `${base}${url}`, 'copia o URL da página');
      await page.waitForFunction(() => document.querySelector('[data-copy-link]').classList.contains('done'));
      assert.equal(await live(linkOk), linkOk, 'região viva anuncia o sucesso');

      const markdownUrl = await page.$eval('[data-copy-markdown]', element => element.dataset.copyMarkdown);
      assert.doesNotMatch(markdownUrl, /\/\.md$/, 'o URL do Markdown não pode ser «/.md»');
      const expected = await readFile(path.join(root, markdownUrl.replace(/^\/(pt-PT|en)\//, '')), 'utf8').catch(() => null)
        ?? await (await fetch(`${base}${markdownUrl}`)).text();
      await page.click('[data-copy-markdown]');
      await page.waitForFunction(() => window.__copied.length === 2);
      assert.equal(await page.evaluate(() => window.__copied[1]), expected, 'copia o Markdown servido');
      assert.ok(expected.length > 50);
      assert.equal(await live(mdOk), mdOk);

      // Falha real da área de transferência: erro de cópia, nunca de feedback visual.
      await page.evaluate(() => { Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async () => { throw new DOMException('negado', 'NotAllowedError'); } } }); });
      await page.click('[data-copy-link]');
      await page.waitForFunction(text => [...document.querySelectorAll('.toast')].some(t => t.textContent === text), {}, linkFail);
      await page.click('[data-copy-markdown]');
      await page.waitForFunction(text => [...document.querySelectorAll('.toast')].some(t => t.textContent === text), {}, mdFail);

      // Falha do feedback visual não transforma uma cópia bem-sucedida em erro.
      await page.evaluate(() => { window.__copied = []; Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async v => { window.__copied.push(v); } } }); });
      await page.$eval('[data-copy-link]', element => Object.defineProperty(element, 'classList', { get() { throw new Error('sem classList'); } }));
      await page.click('[data-copy-link]');
      await page.waitForFunction(() => window.__copied.length === 1);
      await page.waitForFunction(text => [...document.querySelectorAll('.toast')].some(t => t.textContent === text), {}, linkOk);
      assert.deepEqual(problems, [], 'sem erros de página nem violações de CSP');
      await page.close();
    }
  } finally { await browser.close(); server.close(); }
});
