// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera as capturas e os vídeos do cofre Web de demonstração (/vault-demo) para a Ajuda, a partir de um servidor local já a correr.
// Só usa dados fictícios (o cofre de demonstração vive na memória do separador). Uso:
//   node scripts/capture-web-media.mjs --base http://127.0.0.1:5291 --out <pasta de saída> [--only stills|videos]
// Requer Chrome (PUPPETEER_EXECUTABLE_PATH) e FFmpeg no PATH (FFMPEG_PATH). Não publica nada nem fala com serviços externos.
import { mkdir, mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { createCapture, sleep } from './capture-lib.mjs';

const arg = (name, fallback) => process.argv.includes(name) ? process.argv[process.argv.indexOf(name) + 1] : fallback;
const base = arg('--base', 'http://127.0.0.1:5291');
const out = path.resolve(arg('--out', 'media-out'));
const only = arg('--only', 'all');
const chrome = process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe';
const MASTER = 'Principal-demo-fictícia-1!';
const work = await mkdtemp(path.join(tmpdir(), 'pv-help-media-'));
await mkdir(out, { recursive: true });
const { open, refuseCookies, shot, Recorder } = createCapture({ out, work, chrome });


async function unlockDemo(page) {
  await page.goto(`${base}/vault-demo`, { waitUntil: 'networkidle0' });
  await refuseCookies(page);
  await page.type('[data-vault-password]', MASTER);
  await page.click('[data-vault-unlock]');
  await page.waitForSelector('[data-vault-new]', { visible: true });
  await sleep(600);
}

async function createEntry(page, { name, user, url, folder, favorite, password }) {
  await page.click('[data-vault-new]');
  await page.waitForSelector('#vault-entry-form-name', { visible: true });
  await page.type('#vault-entry-form-name', name);
  await page.type('#vault-entry-form-username', user);
  if (password) await page.type('#vault-entry-form-password', password); else await page.click('[data-vault-entry-form-generate]');
  await page.type('#vault-entry-form-url', url);
  if (folder) await chooseFolder(page, folder);
  if (favorite) await page.click('[data-vault-entry-form-favorite]');
  await page.click('[data-vault-entry-form-save]');
  await sleep(700);
}

async function chooseFolder(page, folder) {
  const existing = await page.evaluate(wanted => [...document.querySelectorAll('#vault-entry-folder-select option')].find(option => option.textContent.trim() === wanted)?.value, folder);
  if (existing) { await page.select('#vault-entry-folder-select', existing); return; }
  const create = await page.evaluate(() => [...document.querySelectorAll('#vault-entry-folder-select option')].find(option => /Nova pasta/.test(option.textContent)).value);
  await page.select('#vault-entry-folder-select', create);
  await page.type('#vault-entry-form-category', folder);
}

const sampleEntries = [
  { name: 'GitHub', user: 'pessoa-dev', url: 'https://github.example', folder: 'Trabalho', favorite: true },
  { name: 'Banco de exemplo', user: 'pessoa@exemplo.pt', url: 'https://banco.example', folder: 'Pessoal' },
  { name: 'Email de exemplo', user: 'pessoa@exemplo.pt', url: 'https://correio.example', folder: 'Pessoal', favorite: true },
  { name: 'Streaming de exemplo', user: 'casa@exemplo.pt', url: 'https://streaming.example', folder: 'Casa' }
];


async function stills() {
  const { browser, page } = await open({ width: 1280, height: 960 });
  await page.goto(`${base}/vault-demo`, { waitUntil: 'networkidle0' });
  await refuseCookies(page);
  await shot(page, 'web-desbloquear-pt-PT-1280.webp');
  await page.type('[data-vault-password]', MASTER);
  await page.click('[data-vault-unlock]');
  await page.waitForSelector('[data-vault-new]', { visible: true });
  await sleep(700);
  await shot(page, 'web-cofre-vazio-pt-PT-1280.webp');
  await page.click('[data-vault-new]');
  await page.waitForSelector('#vault-entry-form-name', { visible: true });
  await page.type('#vault-entry-form-name', 'GitHub');
  await page.type('#vault-entry-form-username', 'pessoa-dev');
  await page.click('[data-vault-entry-form-generate]');
  await page.type('#vault-entry-form-url', 'https://github.example');
  await chooseFolder(page, 'Trabalho');
  await sleep(300);
  await shot(page, 'web-nova-password-formulario-pt-PT-1280.webp');
  await page.click('[data-vault-entry-form-favorite]');
  await page.click('[data-vault-entry-form-save]');
  await sleep(700);
  for (const entry of sampleEntries.slice(1)) await createEntry(page, entry);
  await page.evaluate(() => [...document.querySelectorAll('button[data-kind][data-key]')].find(button => button.textContent.includes('GitHub'))?.click());
  await sleep(500);
  await shot(page, 'web-lista-e-detalhe-pt-PT-1280.webp');
  await page.click('[data-vault-copy-password]');
  await sleep(400);
  await shot(page, 'web-copiar-password-pt-PT-1280.webp');
  await page.click('[data-vault-drawer-close]').catch(() => {});
  await page.evaluate(() => [...document.querySelectorAll('[data-vault-nav]')].find(button => button.textContent.trim() === 'Favoritos').click());
  await sleep(600);
  await shot(page, 'web-favoritos-pt-PT-1280.webp');
  await page.evaluate(() => [...document.querySelectorAll('[data-vault-nav]')].find(button => button.textContent.trim() === 'Pastas').click());
  await sleep(600);
  await shot(page, 'web-pastas-pt-PT-1280.webp');
  await page.evaluate(() => [...document.querySelectorAll('[data-vault-nav]')].find(button => button.textContent.trim() === 'Passwords').click());
  await sleep(400);
  await page.type('[data-vault-search]', 'banco');
  await sleep(600);
  await shot(page, 'web-pesquisa-pt-PT-1280.webp');
  await page.goto(`${base}/entrar`, { waitUntil: 'networkidle0' });
  await refuseCookies(page);
  await shot(page, 'web-entrar-email-pt-PT-1280.webp');
  await browser.close();
}

async function recordPastasEFavoritos() {
  const { browser, page } = await open({ width: 1280, height: 900 });
  await unlockDemo(page);
  const rec = new Recorder(page, 'pastas-favoritos'); await rec.prepare();
  await rec.hold(1.2);
  await rec.cue('Cada password pode ir para uma pasta e ser marcada como favorita.', 'Each password can go in a folder and be marked as a favourite.', 3.4);
  await rec.click('[data-vault-new]');
  await rec.type('#vault-entry-form-name', 'GitHub');
  await rec.type('#vault-entry-form-username', 'pessoa-dev');
  await rec.click('[data-vault-entry-form-generate]');
  await rec.type('#vault-entry-form-url', 'https://github.example');
  await rec.cue('Em «Pasta», escolhe «Nova pasta…» e dá-lhe um nome.', 'Under “Folder”, pick “New folder…” and name it.', 3.2);
  const create = await page.evaluate(() => [...document.querySelectorAll('#vault-entry-folder-select option')].find(option => /Nova pasta/.test(option.textContent)).value);
  await page.select('#vault-entry-folder-select', create); await rec.hold(.6);
  await rec.type('#vault-entry-form-category', 'Trabalho');
  await rec.cue('Marca «Favorito» e guarda.', 'Tick “Favourite” and save.', 2.6);
  await rec.click('[data-vault-entry-form-favorite]');
  await rec.click('[data-vault-entry-form-save]', { after: 1.1 });
  await rec.page.evaluate(() => [...document.querySelectorAll('[data-vault-nav]')].find(button => button.textContent.trim() === 'Favoritos').click());
  await rec.cue('Em «Favoritos» ficam só as passwords marcadas com a estrela.', 'The “Favourites” list only shows passwords you starred.', 3);
  await rec.hold(2.4);
  await rec.page.evaluate(() => [...document.querySelectorAll('[data-vault-nav]')].find(button => button.textContent.trim() === 'Pastas').click());
  await rec.cue('Em «Pastas» vês as passwords agrupadas por pasta.', 'Under “Folders” you see passwords grouped by folder.', 3);
  await rec.hold(2.6);
  await rec.finish({ base: 'web-pastas-e-favoritos' });
  await browser.close();
}

async function recordPesquisar() {
  const { browser, page } = await open({ width: 1280, height: 900 });
  await unlockDemo(page);
  for (const entry of sampleEntries) await createEntry(page, entry);
  await page.evaluate(() => document.querySelector('[data-vault-drawer-close]')?.click());
  await sleep(500);
  const rec = new Recorder(page, 'pesquisar'); await rec.prepare();
  await rec.hold(1.2);
  await rec.cue('Escreve parte do nome, do utilizador ou do site na pesquisa.', 'Type part of the name, user or site in the search box.', 3);
  await rec.type('[data-vault-search]', 'banco', { chunk: 1 });
  await rec.hold(1.4);
  await rec.cue('Abre o resultado para ver o detalhe.', 'Open the result to see the details.', 2.4);
  await rec.click('button[data-kind][data-key]', { after: 1.2 });
  await rec.cue('«Copiar a password» copia-a; a área de transferência é limpa depois de algum tempo.', '“Copy the password” copies it; the clipboard is cleared after a while.', 3.6);
  await rec.click('[data-vault-copy-password]', { after: 2.2 });
  await rec.finish({ base: 'web-pesquisar-e-copiar' });
  await browser.close();
}

async function recordEditar() {
  const { browser, page } = await open({ width: 1280, height: 900 });
  await unlockDemo(page);
  await createEntry(page, sampleEntries[0]);
  const rec = new Recorder(page, 'editar'); await rec.prepare();
  await rec.hold(1.2);
  await rec.cue('Escolhe a password e prime «Editar».', 'Pick the password and press “Edit”.', 2.6);
  await rec.click('[data-vault-entry-edit]', { after: 1 });
  await rec.cue('Altera o que precisares, por exemplo o utilizador.', 'Change what you need, for example the user.', 3);
  await page.evaluate(() => { document.querySelector('#vault-entry-form-username').value = ''; });
  await rec.type('#vault-entry-form-username', 'pessoa-dev-2');
  await rec.cue('Guarda. A alteração aparece logo no detalhe.', 'Save. The change shows straight away in the details.', 3);
  await rec.click('[data-vault-entry-form-save]', { after: 2 });
  await rec.finish({ base: 'web-editar-password' });
  await browser.close();
}

async function recordBloquear() {
  const { browser, page } = await open({ width: 1280, height: 900 });
  await unlockDemo(page);
  await createEntry(page, sampleEntries[0]);
  await page.evaluate(() => document.querySelector('[data-vault-drawer-close]')?.click());
  await sleep(500);
  const rec = new Recorder(page, 'bloquear'); await rec.prepare();
  await rec.hold(1.2);
  await rec.cue('Quando acabares, prime «Bloquear».', 'When you are done, press “Lock”.', 2.6);
  await rec.click('[data-vault-lock]', { after: 1.4 });
  await rec.cue('O cofre fecha: precisas da password principal para o abrir outra vez.', 'The vault closes: you need the master password to open it again.', 3.4);
  await rec.hold(1.8);
  await rec.type('[data-vault-password]', MASTER, { chunk: 3 });
  await rec.cue('Escreve a password principal e prime «Desbloquear».', 'Type the master password and press “Unlock”.', 3);
  await rec.click('[data-vault-unlock]', { after: 2 });
  await rec.finish({ base: 'web-bloquear-e-desbloquear' });
  await browser.close();
}


try {
  if (only !== 'videos') await stills();
  if (only !== 'stills') { await recordPastasEFavoritos(); await recordPesquisar(); await recordEditar(); await recordBloquear(); }
} finally {
  await rm(work, { recursive: true, force: true });
}
