// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Ferramentas partilhadas pelos scripts de captura da Ajuda: Chrome (Puppeteer), imagens WebP e gravador de vídeo por fotogramas com
// cursor desenhado e legendas pt-PT/en. Só dados fictícios; não publica nada nem fala com serviços externos.
import { mkdir, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { createHmac } from 'node:crypto';
import puppeteer from 'puppeteer';
import { encodeVideo, ffmpeg, toWebp, writeCaptions } from './media-lib.mjs';

export const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const base32 = value => { const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; let bits = ''; for (const character of value.replace(/[\s=]/g, '').toUpperCase()) bits += alphabet.indexOf(character).toString(2).padStart(5, '0'); const bytes = []; for (let index = 0; index + 8 <= bits.length; index += 8) bytes.push(parseInt(bits.slice(index, index + 8), 2)); return Buffer.from(bytes); };
/** Código TOTP de 6 dígitos para o segredo (base32) mostrado no ecrã de registo do Authenticator. Só para contas de demonstração. */
export function totp(secret) {
  const counter = Buffer.alloc(8); counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000)));
  const hash = createHmac('sha1', base32(secret)).update(counter).digest(); const offset = hash[19] & 15;
  return String((((hash[offset] & 127) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3]) % 1000000).padStart(6, '0');
}

export function createCapture({ out, work, chrome = process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe' }) {
  async function open(viewport, { mobile = false } = {}) {
    const browser = await puppeteer.launch({ headless: true, executablePath: chrome, args: ['--disable-gpu', '--lang=pt-PT'] });
    const page = await browser.newPage();
    await page.setViewport({ ...viewport, deviceScaleFactor: 1, isMobile: mobile, hasTouch: mobile });
    return { browser, page };
  }
  async function refuseCookies(page) {
    await page.click('[data-consent-choice]:last-of-type').catch(() => {});
    await sleep(250);
  }
  async function shot(page, file, { width = 1280 } = {}) {
    const png = path.join(work, `${path.basename(file, '.webp')}.png`);
    await page.evaluate(() => { const cursor = document.getElementById('__help-cursor'); if (cursor) cursor.style.display = 'none'; });
    await page.screenshot({ path: png });
    await page.evaluate(() => { const cursor = document.getElementById('__help-cursor'); if (cursor) cursor.style.display = ''; });
    await toWebp(png, path.join(out, file), { width });
    console.log('imagem', file);
  }
  /** Gravador por fotogramas: captura PNG em instantes escolhidos, com cursor visível e destaque do elemento clicado. */
  class Recorder {
    constructor(page, name) { this.page = page; this.name = name; this.dir = path.join(work, name); this.frames = []; this.cues = []; this.elapsed = 0; this.last = null; this.cursor = { x: 640, y: 450 }; }
    async prepare() {
      await mkdir(this.dir, { recursive: true });
      await this.page.evaluate(() => {
        if (document.getElementById('__help-cursor')) return;
        const cursor = document.createElement('div');
        cursor.id = '__help-cursor';
        Object.assign(cursor.style, { position: 'fixed', left: '0px', top: '0px', width: '22px', height: '22px', marginLeft: '-11px', marginTop: '-11px', borderRadius: '50%', border: '3px solid #ffffff', background: 'rgba(78,155,255,.75)', boxShadow: '0 0 0 2px rgba(0,0,0,.55)', zIndex: '2147483647', pointerEvents: 'none', transition: 'none' });
        document.body.append(cursor);
      });
    }
    async frame(seconds) {
      const file = path.join(this.dir, `f${String(this.frames.length).padStart(4, '0')}.png`);
      await this.page.screenshot({ path: file });
      const now = Date.now();
      const real = this.last ? Math.min(.25, Math.max(.06, (now - this.last) / 1000)) : .2;
      this.last = now;
      const length = seconds ?? real;
      this.frames.push({ file, seconds: length });
      this.elapsed += length;
    }
    async hold(seconds) { await this.frame(seconds); this.last = Date.now(); }
    // A legenda fica no ecrã o tempo de leitura: antes de começar a seguinte (ou de acabar), o vídeo espera o que faltar.
    async settle() {
      const previous = this.cues.at(-1);
      if (!previous) return;
      const missing = previous.end - this.elapsed;
      if (missing > 0) await this.hold(missing);
    }
    async cue(pt, en, length) { await this.settle(); this.cues.push({ start: this.elapsed, end: this.elapsed + length, pt, en }); }
    async setCursor(x, y, pressed = false) {
      this.cursor = { x, y };
      await this.page.evaluate((px, py, down) => { const cursor = document.getElementById('__help-cursor'); cursor.style.left = `${px}px`; cursor.style.top = `${py}px`; cursor.style.transform = down ? 'scale(1.6)' : 'scale(1)'; }, x, y, pressed);
    }
    async centre(selector) {
      await this.page.waitForSelector(selector, { visible: true });
      const box = await (await this.page.$(selector)).boundingBox();
      return { x: box.x + box.width / 2, y: box.y + box.height / 2 };
    }
    async moveTo(x, y, steps = 7) {
      const from = this.cursor;
      for (let step = 1; step <= steps; step++) {
        const ease = 1 - Math.pow(1 - step / steps, 3);
        await this.setCursor(from.x + (x - from.x) * ease, from.y + (y - from.y) * ease);
        await this.frame();
      }
    }
    async click(selector, { after = .5 } = {}) {
      const point = await this.centre(selector);
      await this.moveTo(point.x, point.y);
      await this.setCursor(point.x, point.y, true);
      await this.frame(.12);
      await this.page.click(selector);
      await this.setCursor(point.x, point.y, false);
      await sleep(160);
      await this.hold(after);
    }
    async type(selector, text, { after = .35, chunk = 2 } = {}) {
      const point = await this.centre(selector);
      await this.moveTo(point.x, point.y, 5);
      await this.page.click(selector);
      for (let index = 0; index < text.length; index += chunk) {
        await this.page.type(selector, text.slice(index, index + chunk));
        await this.frame(.14);
      }
      await this.hold(after);
    }
    async finish({ base: videoBase, width = 960, poster }) {
      await this.settle();
      const outDir = out;
      await writeCaptions({ outDir, base: videoBase, cues: this.cues });
      const sizes = await encodeVideo({ frames: this.frames, outDir, base: videoBase, width, posterFile: poster ?? this.frames.at(-1).file });
      await writeFile(path.join(outDir, `${videoBase}.meta.json`), JSON.stringify({ base: videoBase, duration: Number(this.elapsed.toFixed(1)), width, sizes }), 'utf8');
      console.log('vídeo', videoBase, `${this.elapsed.toFixed(1)} s`, sizes);
    }
  }

  /**
   * Gravador EM TEMPO REAL: grava o ecrã do browser (CDP screencast via Puppeteer, ffmpeg), com cursor desenhado, cortes das esperas
   * e legendas PT-PT/EN sincronizadas. Mesma interface do Recorder por fotogramas (prepare, hold, cue, click, type, finish).
   * Só grava o separador do Chrome controlado pelo script (ecrã virtual): nunca o ecrã real do utilizador.
   */
  class LiveRecorder {
    constructor(page, name) { this.page = page; this.name = name; this.dir = path.join(work, name); this.cues = []; this.cuts = []; this.cutStart = null; this.cursor = { x: 640, y: 450 }; this.t0 = 0; this.raw = path.join(this.dir, 'raw.webm'); }
    get now() { return (Date.now() - this.t0) / 1000; }
    async ensureCursor() {
      await this.page.evaluate(() => {
        if (document.getElementById('__help-cursor')) return;
        const cursor = document.createElement('div'); cursor.id = '__help-cursor';
        Object.assign(cursor.style, { position: 'fixed', left: '640px', top: '450px', width: '22px', height: '22px', marginLeft: '-11px', marginTop: '-11px', borderRadius: '50%', border: '3px solid #ffffff', background: 'rgba(37,99,235,.55)', boxShadow: '0 0 0 2px rgba(0,0,0,.45)', zIndex: '2147483647', pointerEvents: 'none', transition: 'transform .08s' });
        document.body.append(cursor);
      });
    }
    async prepare() {
      if (this.screen) { await this.ensureCursor(); return; }
      await mkdir(this.dir, { recursive: true }); await this.ensureCursor();
      this.screen = await this.page.screencast({ path: this.raw, fps: 30 });
      await sleep(400); this.t0 = Date.now();
    }
    async frame() { await sleep(20); }
    async hold(seconds) { await sleep(seconds * 1000); }
    async settle() { const previous = this.cues.at(-1); if (previous) { const missing = previous.end - this.now; if (missing > 0) await sleep(missing * 1000); } }
    async cue(pt, en, length) { await this.settle(); this.cues.push({ start: this.now, end: this.now + length, pt, en }); }
    cutBegin() { this.cutStart = this.now; }
    cutEnd() { if (this.cutStart !== null) { this.cuts.push([this.cutStart, this.now]); this.cutStart = null; } }
    async setCursor(x, y, pressed = false) {
      this.cursor = { x, y }; await this.ensureCursor();
      await this.page.evaluate((px, py, down) => { const c = document.getElementById('__help-cursor'); c.style.left = px + 'px'; c.style.top = py + 'px'; c.style.transform = down ? 'scale(.7)' : 'scale(1)'; }, x, y, pressed);
    }
    async centre(selector) { await this.page.waitForSelector(selector, { visible: true }); const box = await (await this.page.$(selector)).boundingBox(); return { x: box.x + box.width / 2, y: box.y + box.height / 2 }; }
    async moveTo(x, y, steps = 22) {
      const from = this.cursor;
      for (let step = 1; step <= steps; step++) { const ease = 1 - Math.pow(1 - step / steps, 3); await this.setCursor(from.x + (x - from.x) * ease, from.y + (y - from.y) * ease); await sleep(16); }
    }
    async click(selector, { after = .5 } = {}) {
      const point = await this.centre(selector);
      await this.moveTo(point.x, point.y); await this.setCursor(point.x, point.y, true); await sleep(140);
      await this.page.click(selector); await this.setCursor(point.x, point.y, false); await sleep(after * 1000);
    }
    async clickHandle(handle, { after = .5 } = {}) {
      const box = await handle.boundingBox(); if (!box) throw new Error('Elemento sem caixa visível');
      const x = box.x + box.width / 2, y = box.y + box.height / 2;
      await this.moveTo(x, y); await this.setCursor(x, y, true); await sleep(140);
      await this.page.mouse.click(x, y); await this.setCursor(x, y, false); await sleep(after * 1000);
    }
    async type(selector, text, { after = .35, delay = 55 } = {}) {
      const point = await this.centre(selector);
      await this.moveTo(point.x, point.y, 14); await this.page.click(selector);
      await this.page.type(selector, text, { delay });
      for (let attempt = 0; attempt < 2 && (await this.page.$eval(selector, input => input.value.length)) !== text.length; attempt++) {
        await this.page.$eval(selector, input => { input.value = ''; });
        await this.page.click(selector); await this.page.type(selector, text, { delay });
      }
      await sleep(after * 1000);
    }
    async finish({ base: videoBase, width = 1280, poster }) {
      await this.settle(); await sleep(600); this.cutEnd();
      await this.screen.stop();
      const total = this.now;
      const cuts = this.cuts.map(([a, b]) => [Math.max(0, a), Math.min(total, b)]).filter(([a, b]) => b > a);
      const removed = time => cuts.reduce((sum, [a, b]) => sum + Math.max(0, Math.min(time, b) - a), 0);
      const cues = this.cues.map(cue => ({ ...cue, start: cue.start - removed(cue.start), end: cue.end - removed(cue.end) })).filter(cue => cue.end > cue.start);
      await writeCaptions({ outDir: out, base: videoBase, cues });
      const keep = cuts.length ? 'select=' + cuts.map(([a, b]) => 'not(between(t\,' + a.toFixed(2) + '\,' + b.toFixed(2) + '))').join('*') + ',setpts=N/FRAME_RATE/TB,' : '';
      const filter = 'fps=30,' + keep + 'scale=' + width + ':-2:flags=lanczos,format=yuv420p';
      await ffmpeg(['-i', this.raw, '-vf', filter, '-an', '-c:v', 'libvpx-vp9', '-crf', '37', '-b:v', '0', '-row-mt', '1', '-deadline', 'good', '-cpu-used', '2', path.join(out, videoBase + '.webm')]);
      await ffmpeg(['-i', this.raw, '-vf', filter, '-an', '-c:v', 'libx264', '-profile:v', 'main', '-crf', '29', '-preset', 'slow', '-movflags', '+faststart', path.join(out, videoBase + '.mp4')]);
      const duration = (total - cuts.reduce((sum, [a, b]) => sum + (b - a), 0));
      await ffmpeg(['-ss', String(Math.min(duration - 0.2, Math.max(1, (this.cues[0]?.start ?? 1) + 2))), '-i', path.join(out, videoBase + '.mp4'), '-frames:v', '1', path.join(this.dir, 'poster.png')]);
      await toWebp(path.join(this.dir, 'poster.png'), path.join(out, videoBase + '-poster.webp'), { width, quality: 80 });
      const sizes = { webm: (await stat(path.join(out, videoBase + '.webm'))).size, mp4: (await stat(path.join(out, videoBase + '.mp4'))).size };
      await writeFile(path.join(out, videoBase + '.meta.json'), JSON.stringify({ base: videoBase, duration: Number(duration.toFixed(1)), width, sizes, live: true }), 'utf8');
      console.log('vídeo real', videoBase, duration.toFixed(1) + ' s', sizes);
    }
  }
  return { open, refuseCookies, shot, Recorder, LiveRecorder };
}
