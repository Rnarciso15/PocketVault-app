// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Verificação local da UI: contraste WCAG 2.2 AA, overflow, teclado, modal/zoom e fundos claros.
// Requer o preview em HELP_PREVIEW_URL (por omissão http://127.0.0.1:4174). Não contacta redes externas.
import puppeteer from 'puppeteer';

const base = process.env.HELP_PREVIEW_URL || 'http://127.0.0.1:4174';
const executablePath = process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe';
const browser = await puppeteer.launch({ headless: true, executablePath, args: ['--disable-gpu'] });
const report = { contrast: [], overflow: [], keyboard: {}, viewer: {}, whiteBg: [], consoleErrors: [] };

const contrastProbe = () => {
  const parse = c => c.match(/[\d.]+/g).map(Number);
  const lin = v => { v /= 255; return v <= .03928 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4; };
  const lum = ([r, g, b]) => .2126 * lin(r) + .7152 * lin(g) + .0722 * lin(b);
  const bgOf = el => {
    let layers = [];
    for (let e = el; e; e = e.parentElement) {
      const c = parse(getComputedStyle(e).backgroundColor);
      if ((c[3] ?? 1) > 0) layers.push(c);
      if ((c[3] ?? 1) === 1) break;
    }
    let out = [30, 32, 36];
    for (const c of layers.reverse()) { const a = c[3] ?? 1; out = out.map((v, i) => c[i] * a + v * (1 - a)); }
    return out;
  };
  const ratio = (a, b) => { const [x, y] = [lum(a), lum(b)].sort((m, n) => n - m); return (x + .05) / (y + .05); };
  const sel = ['h1', '.lede', '.article-body p', '.article-body a', '.article-body code', '.eyebrow', '.breadcrumbs a', '.breadcrumbs span:last-child', '.nav-subgroup a', '.nav-subgroup a[aria-current=page]', '.nav-subgroup h3', '.nav-group>summary', '.toc a', '.toc h2', '.article-card h3', '.article-card p', '.article-card>span', '.article-card small', '.search input', '.search input::placeholder', '.button', '.article-actions button', '.diagram figcaption .cap', '.diagram figcaption button', '.callout', '.callout-draft', '.pager a', '.pager small', '.footer', '.footer a', '.draft-label', '.preview-banner', '.hero-main>p', '.hero-hints a', '.nav-links a', '.home-link', '.all-articles', '.muted', 'kbd', '.article-meta'];
  const rows = [];
  for (const s of sel) {
    const el = document.querySelector(s.replace('::placeholder', ''));
    if (!el || !el.getClientRects().length) continue;
    const cs = getComputedStyle(el, s.endsWith('::placeholder') ? '::placeholder' : null);
    const fg = parse(cs.color); const bg = bgOf(el);
    const a = fg[3] ?? 1; const mixed = fg.slice(0, 3).map((v, i) => v * a + bg[i] * (1 - a));
    const size = parseFloat(cs.fontSize); const bold = +cs.fontWeight >= 700;
    const large = size >= 24 || (size >= 18.66 && bold);
    rows.push({ s, ratio: +ratio(mixed, bg).toFixed(2), need: large ? 3 : 4.5 });
  }
  return rows;
};

try {
  for (const url of ['/', '/seguranca/seguranca-e-limites/', '/comecar/criar-cofre-de-teste/', '/artigos/', '/nao-existe/']) {
    const page = await browser.newPage();
    page.on('console', m => { if (m.type() === 'error' && !url.includes('nao-existe')) report.consoleErrors.push(`${url}: ${m.text()}`); });
    page.on('pageerror', e => report.consoleErrors.push(`${url}: ${e.message}`));
    await page.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'light' }]);
    for (const w of [1920, 1440, 768, 390, 360, 320]) {
      await page.setViewport({ width: w, height: 900 });
      await page.goto(base + url, { waitUntil: 'networkidle0' });
      const wide = await page.evaluate(() => ({ doc: document.documentElement.scrollWidth, win: innerWidth }));
      if (wide.doc > wide.win) report.overflow.push(`${url} @${w}: scrollWidth ${wide.doc} > ${wide.win}`);
      if (w === 1440) {
        const rows = await page.evaluate(contrastProbe);
        for (const r of rows) report.contrast.push({ url, ...r });
        report.whiteBg.push(...await page.evaluate(() => [...document.querySelectorAll('body *')].filter(e => { const m = getComputedStyle(e).backgroundColor.match(/[\d.]+/g); return m && (m[3] === undefined || +m[3] > .5) && (m[0] * 299 + m[1] * 587 + m[2] * 114) / 1000 > 110 && e.getClientRects().length; }).map(e => `${location.pathname} ${e.tagName}.${e.className}`)));
      }
    }
    await page.close();
  }
  // Alvos de toque (mobile) e teclado
  const page = await browser.newPage();
  await page.setViewport({ width: 390, height: 844 });
  await page.goto(base + '/seguranca/seguranca-e-limites/', { waitUntil: 'networkidle0' });
  report.touchSmall = await page.evaluate(() => [...document.querySelectorAll('a,button,summary,input')].filter(e => e.getClientRects().length && !e.closest('.sidebar:not(.open)') && !e.closest('p,li,.search-results,.toc,.related,.breadcrumbs,.footer')).map(e => { const r = e.getBoundingClientRect(); return { n: (e.textContent || e.getAttribute('aria-label') || e.tagName).trim().slice(0, 28), w: Math.round(r.width), h: Math.round(r.height) }; }).filter(r => r.h < 40 || r.w < 40));
  await page.click('.menu-button');
  report.keyboard.menuOpen = await page.$eval('#sidebar', e => e.classList.contains('open'));
  await page.keyboard.press('Escape');
  report.keyboard.menuClosedByEscape = await page.$eval('#sidebar', e => !e.classList.contains('open'));
  await page.setViewport({ width: 1440, height: 900 });
  await page.goto(base + '/seguranca/seguranca-e-limites/', { waitUntil: 'networkidle0' });
  // Tab até ao botão Ampliar com o teclado
  let reached = false; const order = [];
  for (let i = 0; i < 60 && !reached; i++) { await page.keyboard.press('Tab'); const d = await page.evaluate(() => ({ z: document.activeElement.hasAttribute('data-zoom'), t: (document.activeElement.textContent || document.activeElement.getAttribute('aria-label') || '').trim().slice(0, 20), ring: getComputedStyle(document.activeElement).outlineStyle !== 'none' && parseFloat(getComputedStyle(document.activeElement).outlineWidth) >= 2 })); order.push(d); reached = d.z; }
  report.keyboard.reachedZoomByTab = reached; report.keyboard.tabsToZoom = order.length; report.keyboard.focusRingOnZoom = order.at(-1)?.ring;
  report.keyboard.skipLinkFirst = /Saltar/.test(order[0]?.t ?? '');
  await page.keyboard.press('Enter');
  const v = async () => page.evaluate(() => ({ open: document.querySelector('#viewer').open, z: document.querySelector('[data-zoom-level]').textContent, focus: document.activeElement.className }));
  report.viewer.afterEnter = await v();
  await page.keyboard.press('+'); report.viewer.afterPlus = (await v()).z;
  await page.keyboard.press('+'); report.viewer.afterPlus2 = (await v()).z;
  await page.keyboard.press('0'); report.viewer.afterReset = (await v()).z;
  report.viewer.noPageOverflowWhileOpen = await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth);
  await page.keyboard.press('Escape');
  report.viewer.closed = !(await v()).open;
  report.viewer.focusRestored = await page.evaluate(() => document.activeElement.hasAttribute('data-zoom'));
  // Visualizador: enquadramento inicial completo, centragem, barra visível, zoom, deslocação e "Ajustar"
  const geometry = () => page.evaluate(() => {
    const rect = e => { const r = e.getBoundingClientRect(); return { l: r.left, t: r.top, r: r.right, b: r.bottom, w: r.width, h: r.height }; };
    const stage = document.querySelector('.viewer-stage'); const img = stage.querySelector('img'); const bar = document.querySelector('.viewer-bar');
    return { stage: rect(stage), img: rect(img), bar: rect(bar), scrollW: stage.scrollWidth, clientW: stage.clientWidth, scrollH: stage.scrollHeight, clientH: stage.clientHeight, zoom: document.querySelector('[data-zoom-level]').textContent, vw: innerWidth, vh: innerHeight, pageOverflow: document.documentElement.scrollWidth > innerWidth };
  });
  const inside = g => g.img.l >= g.stage.l - 1 && g.img.r <= g.stage.r + 1 && g.img.t >= g.stage.t - 1 && g.img.b <= g.stage.b + 1;
  const centered = g => Math.abs((g.img.l - g.stage.l) - (g.stage.r - g.img.r)) <= 2 && Math.abs((g.img.t - g.stage.t) - (g.stage.b - g.img.b)) <= 2;
  report.viewerFit = {};
  for (const [w, h] of [[360, 740], [390, 844], [768, 1024], [1440, 900]]) {
    await page.setViewport({ width: w, height: h });
    await page.goto(base + '/seguranca/seguranca-e-limites/', { waitUntil: 'networkidle0' });
    await page.click('[data-zoom]');
    await new Promise(r => setTimeout(r, 500));
    const g = await geometry();
    report.viewerFit[w] = { zoom: g.zoom, imageFullyInside: inside(g), centered: centered(g), noScrollAtFit: g.scrollW <= g.clientW && g.scrollH <= g.clientH, barVisible: g.bar.t >= 0 && g.bar.b <= g.vh && g.bar.b <= g.stage.t + 1, dialogFits: !g.pageOverflow, imgSize: Math.round(g.img.w) + 'x' + Math.round(g.img.h) };
    if (w === 360) await page.screenshot({ path: process.env.VIEWER_SHOT || 'viewer-360.png' });
    if (w === 360) {
      await page.click('[data-zoom-in]'); await page.click('[data-zoom-in]'); await page.click('[data-zoom-in]');
      await new Promise(r => setTimeout(r, 200));
      const z = await geometry();
      report.viewerFit[w].zoomed = { zoom: z.zoom, scrollsX: z.scrollW > z.clientW, barStillVisible: z.bar.t >= 0 && z.bar.b <= z.vh, noPageOverflow: !z.pageOverflow, zoomInEnabledBeforeMax: !(await page.$eval('[data-zoom-in]', e => e.disabled)) };
      await page.focus('.viewer-stage'); const before = await page.$eval('.viewer-stage', e => e.scrollLeft);
      await page.keyboard.press('ArrowRight'); await page.keyboard.press('ArrowRight'); await page.keyboard.press('ArrowDown'); await new Promise(r => setTimeout(r, 700));
      report.viewerFit[w].zoomed.keyboardPans = (await page.$eval('.viewer-stage', e => e.scrollLeft)) > before;
      await page.screenshot({ path: (process.env.VIEWER_SHOT || 'viewer-360.png').replace('.png', '-zoomed.png') });
      await page.click('[data-zoom-fit]'); await new Promise(r => setTimeout(r, 200));
      const f = await geometry();
      report.viewerFit[w].afterFitButton = { zoom: f.zoom, imageFullyInside: inside(f), centered: centered(f), scrollLeft: await page.$eval('.viewer-stage', e => e.scrollLeft) };
      await page.keyboard.press('Escape');
      report.viewerFit[w].focusRestored = await page.evaluate(() => document.activeElement.hasAttribute('data-zoom'));
    } else {
      await page.keyboard.press('Escape');
    }
  }
  // Arrastar com o rato em desktop (zoom > 1)
  await page.setViewport({ width: 1440, height: 900 });
  await page.goto(base + '/seguranca/seguranca-e-limites/', { waitUntil: 'networkidle0' });
  await page.click('[data-zoom]'); await new Promise(r => setTimeout(r, 400));
  await page.click('[data-zoom-in]'); await page.click('[data-zoom-in]'); await page.click('[data-zoom-in]'); await page.click('[data-zoom-in]');
  const box = await page.$eval('.viewer-stage', e => { const r = e.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; });
  const s0 = await page.$eval('.viewer-stage', e => e.scrollLeft);
  await page.mouse.move(box.x, box.y); await page.mouse.down(); await page.mouse.move(box.x - 150, box.y - 40, { steps: 5 }); await page.mouse.up();
  report.viewer.mouseDragPans = (await page.$eval('.viewer-stage', e => e.scrollLeft)) > s0;
  await page.keyboard.press('Escape');
  // Pesquisa por teclado
  await page.setViewport({ width: 1440, height: 900 });
  await page.goto(base + '/', { waitUntil: 'networkidle0' });
  await page.keyboard.down('Control'); await page.keyboard.press('k'); await page.keyboard.up('Control');
  report.keyboard.ctrlKFocusesSearch = await page.evaluate(() => document.activeElement.type === 'search');
  await page.keyboard.type('cofre'); await new Promise(r => setTimeout(r, 400));
  report.keyboard.searchResults = await page.$$eval('.search-results:not([hidden]) a', a => a.length);
  await page.keyboard.press('Escape');
  report.keyboard.escapeClosesResults = await page.$$eval('.search-results:not([hidden])', a => a.length === 0);
  // Reduced motion
  await page.emulateMediaFeatures([{ name: 'prefers-reduced-motion', value: 'reduce' }]);
  await page.reload({ waitUntil: 'networkidle0' });
  report.reducedMotion = await page.evaluate(() => { const c = document.querySelector('.article-card'); const d = getComputedStyle(c).transitionDuration; return d; });
} finally { await browser.close(); }

const fails = report.contrast.filter(r => r.ratio < r.need);
console.log(JSON.stringify({ ...report, contrast: undefined, contrastChecked: report.contrast.length, contrastFails: fails, contrastMin: Math.min(...report.contrast.map(r => r.ratio)), whiteBg: [...new Set(report.whiteBg)] }, null, 1));
