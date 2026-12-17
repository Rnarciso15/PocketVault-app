// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { mkdir } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import puppeteer from 'puppeteer';

const site = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repo = path.resolve(site, '../../..');
const output = path.join(repo, 'docs/help-portal/evidence/screenshots');
const baseUrl = process.env.HELP_PREVIEW_URL || 'http://127.0.0.1:4174';
const executablePath = process.env.PUPPETEER_EXECUTABLE_PATH || 'C:\Program Files\Google\Chrome\Application\chrome.exe';
await mkdir(output, { recursive: true });
const browser = await puppeteer.launch({ headless: true, executablePath, args: ['--disable-gpu'] });
try {
  for (const [name, width, height] of [['1920', 1920, 1080], ['1440', 1440, 1000], ['768', 768, 1024], ['390', 390, 844], ['360', 360, 800]]) {
    const page = await browser.newPage();
    await page.setViewport({ width, height, deviceScaleFactor: 1 });
    await page.emulateMediaFeatures([{ name: 'prefers-reduced-motion', value: 'reduce' }]);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
    await page.goto(baseUrl, { waitUntil: 'networkidle0' });
    await page.screenshot({ path: path.join(output, `home-${name}.png`), fullPage: true });
    await page.goto(`${baseUrl}/seguranca/seguranca-e-limites/`, { waitUntil: 'networkidle0' });
    await page.screenshot({ path: path.join(output, `article-${name}.png`), fullPage: true });
    if (errors.length) throw new Error(`${name}: erros no browser: ${errors.join(' | ')}`);
    await page.close();
  }
} finally {
  await browser.close();
}
console.log(`Capturas gravadas em ${path.relative(repo, output)}`);
