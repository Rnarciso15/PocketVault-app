// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Capturas e vídeos do fluxo REAL da conta Web: criar conta (3 passos), Authenticator, password principal, cofre com notas e documentos,
// definições da conta, MFA e passkey (autenticador virtual do Chrome). Só dados fictícios e uma conta criada de propósito.
//
// Corre contra um servidor Web LOCAL ligado a uma base SQL Server DESCARTÁVEL (LocalDB própria) e com o registo público aberto:
//   PocketVault__Academic__PublicRegistrationEnabled=true, entrega de email DESLIGADA (PocketVault__Email__DeliveryEnabled=false, nenhum email sai).
// Como o email não é enviado, a confirmação do email é marcada diretamente nessa base descartável (passo do laboratório, não do produto;
// as legendas dizem-no). Nunca uses a base, o SMTP nem os segredos de ninguém. Não publica nada nem fala com serviços externos.
//   node scripts/capture-web-account-media.mjs --base http://127.0.0.1:5291 --out <pasta> --sql-instance "(localdb)\pvhelpmedia" --sql-database <base> [--only stills|videos]
// Requer Chrome (PUPPETEER_EXECUTABLE_PATH), FFmpeg (FFMPEG_PATH) e sqlcmd no PATH.
import { execFileSync } from 'node:child_process';
import { mkdir, mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { createCapture, sleep, totp } from './capture-lib.mjs';
import { minimalPdf } from './sample-files.mjs';

const arg = (name, fallback) => process.argv.includes(name) ? process.argv[process.argv.indexOf(name) + 1] : fallback;
const base = arg('--base', 'http://127.0.0.1:5291');
const out = path.resolve(arg('--out', 'media-out'));
const only = arg('--only', 'all');
const sqlInstance = arg('--sql-instance', '(localdb)\\pvhelpmedia');
const sqlDatabase = arg('--sql-database');
if (!sqlDatabase || !/^\(localdb\)\\/i.test(sqlInstance)) throw new Error('Usa --sql-instance "(localdb)\\<instância>" e --sql-database <base descartável>: este script só corre contra uma LocalDB descartável.');
const chrome = process.env.PUPPETEER_EXECUTABLE_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe';
const ACCOUNT_PASSWORD = 'Conta-demo-ficticia-77!';
const MASTER = 'Principal-demo-fictícia-1!';
const work = await mkdtemp(path.join(tmpdir(), 'pv-help-account-'));
await mkdir(out, { recursive: true });
const { open, refuseCookies, shot, Recorder, LiveRecorder } = createCapture({ out, work, chrome });

const sql = query => execFileSync('sqlcmd', ['-S', sqlInstance, '-d', sqlDatabase, '-b', '-I', '-Q', query], { encoding: 'utf8' });
const confirmEmailInLab = () => sql("UPDATE accounts SET email_verified = 1; UPDATE academic_account_onboarding SET email_confirmed = 1; INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) SELECT account_id,email_normalized,NEWID(),'verify',SYSDATETIMEOFFSET() FROM accounts a WHERE NOT EXISTS(SELECT 1 FROM account_email_proofs p WHERE p.account_id=a.account_id);");
const clickText = async (page, re, { wait = 1800 } = {}) => {
  const handle = await page.evaluateHandle(source => [...document.querySelectorAll('button, a')].find(element => element.offsetParent && new RegExp(source).test(element.textContent)), re.source);
  if (!handle.asElement()) throw new Error(`Botão não encontrado: ${re}`);
  await handle.asElement().click();
  await sleep(wait);
};
const pageText = page => page.evaluate(() => (document.querySelector('main') ?? document.body).innerText.replace(/\n+/g, ' | '));

/** Escreve o código TOTP; se o Authenticator o recusar (mudança de janela de 30 s), espera pela janela seguinte e repete. */
async function confirmTotp(page, secret, typeCode, rec = null) {
  for (let attempt = 0; attempt < 3; attempt++) {
    await page.$eval('#vault-enroll-code', input => { input.value = ''; });
    await typeCode(totp(secret));
    await page.click('[data-vault-enroll-confirm]');
    await sleep(2500);
    if (!(await pageText(page)).includes('O código não foi aceite')) return;
    rec?.cutBegin?.(); await sleep(30000 - (Date.now() % 30000) + 500); rec?.cutEnd?.();
  }
  throw new Error('O código do Authenticator continua a ser recusado.');
}
const secretOf = page => page.evaluate(() => document.querySelector('.totp-secret')?.textContent.trim());

/** Cria uma conta nova até ao cofre aberto. `rec` (opcional) grava o vídeo; `stills` tira as capturas dos passos. */
async function registerAccount(page, { email, rec = null, stills = false }) {
  await page.goto(`${base}/criar-conta`, { waitUntil: 'networkidle0' });
  await refuseCookies(page);
  const type = (selector, text, options) => rec ? rec.type(selector, text, options) : page.type(selector, text);
  if (rec) { await rec.prepare(); await rec.hold(1.2); await rec.cue('Abre «Criar conta». Escreve o nome, o email e uma password só para a conta.', 'Open “Create account”. Type your name, email and a password for the account only.', 4); }
  await type('#vault-register-first-name', 'Ana', { chunk: 3 });
  await type('#vault-register-last-name', 'Demonstração', { chunk: 3 });
  await type('#vault-register-email', email, { chunk: 4 });
  await type('#vault-register-password', ACCOUNT_PASSWORD, { chunk: 5 });
  if (await page.$('#vault-register-age-declaration')) { if (rec) await rec.click('#vault-register-age-declaration', { after: .6 }); else await page.click('#vault-register-age-declaration'); } // build integrado: declaração de idade
  if (stills) await shot(page, 'web-registo-conta-pt-PT-1280.webp');
  if (rec) await rec.cue('Prime «Continuar». Passo 2: liga a app Authenticator com o QR ou com a chave manual.', 'Press “Continue”. Step 2: link the Authenticator app with the QR code or the manual key.', 4.4);
  await clickText(page, /^\s*Continuar\s*$/, { wait: 3000 });
  await page.waitForSelector('.totp-secret', { visible: true, timeout: 20000 }).catch(async error => { console.log('Sem Authenticator:', (await pageText(page)).slice(400, 1600)); throw error; });
  await sleep(1500); if (rec) await rec.hold(1.4);
  if (stills) await shot(page, 'web-registo-authenticator-pt-PT-1280.webp');
  const secret = await secretOf(page);
  if (stills) {
    await page.type('#vault-enroll-code', '000000');
    await page.click('[data-vault-enroll-confirm]');
    await sleep(2200);
    await shot(page, 'web-registo-codigo-recusado-pt-PT-1280.webp');
  }
  if (rec) await rec.cue('Escreve o código de 6 dígitos que a app mostra. Se for recusado, confirma a hora do telemóvel e tenta o seguinte.', 'Type the 6-digit code the app shows. If it is refused, check your phone clock and try the next one.', 4.6);
  await confirmTotp(page, secret, code => rec ? rec.type('#vault-enroll-code', code, { chunk: 3 }) : page.type('#vault-enroll-code', code), rec);
  if (rec) await rec.hold(1);
  if (stills) await shot(page, 'web-registo-confirmar-email-pt-PT-1280.webp');
  if (rec) await rec.cue('Falta confirmar o email pela ligação que recebes. Neste laboratório nenhum email é enviado: a confirmação foi marcada à mão.', 'You still confirm your email from the link you receive. In this lab no email is sent: the confirmation was marked by hand.', 5);
  confirmEmailInLab();
  await clickText(page, /Verificar novamente/);
  if (rec) await rec.hold(1.6);
  await clickText(page, /Continuar para a conta/, { wait: 3000 });
  if (rec) await rec.hold(.8);
  return { secret, text: await pageText(page) };
}

const sampleEntries = [
  { name: 'GitHub', user: 'pessoa-dev', url: 'https://github.example', folder: 'Trabalho', favorite: true },
  { name: 'Banco de exemplo', user: 'pessoa@exemplo.pt', url: 'https://banco.example', folder: 'Pessoal' },
  { name: 'Email de exemplo', user: 'pessoa@exemplo.pt', url: 'https://correio.example', folder: 'Pessoal', favorite: true }
];
async function createEntry(page, { name, user, url, folder, favorite }) {
  await page.click('[data-vault-new]');
  await page.waitForSelector('#vault-entry-form-name', { visible: true });
  await page.type('#vault-entry-form-name', name);
  await page.type('#vault-entry-form-username', user);
  await page.click('[data-vault-entry-form-generate]');
  await page.type('#vault-entry-form-url', url);
  const create = await page.evaluate(wanted => { const options = [...document.querySelectorAll('#vault-entry-folder-select option')]; return (options.find(option => option.textContent.trim() === wanted) ?? options.find(option => /Nova pasta/.test(option.textContent))).value; }, folder);
  await page.select('#vault-entry-folder-select', create);
  if (await page.evaluate(() => getComputedStyle(document.querySelector('#vault-entry-form-category')).display !== 'none' && document.querySelector('#vault-entry-form-category').offsetParent)) await page.type('#vault-entry-form-category', folder);
  if (favorite) await page.click('[data-vault-entry-form-favorite]');
  await page.click('[data-vault-entry-form-save]');
  await sleep(800);
}
const nav = (page, label) => page.evaluate(wanted => [...document.querySelectorAll('[data-vault-nav]')].find(button => button.textContent.trim() === wanted)?.click(), label);

/** Cria o cofre (password principal) e passa o convite de passkey, se aparecer. */
async function createVault(page, { rec = null, stills = false } = {}) {
  await page.goto(`${base}/vault`, { waitUntil: 'networkidle0' });
  const flow = await Promise.race([
    page.waitForSelector('#vault-local-create-password', { visible: true, timeout: 20000 }).then(() => 'local'),
    page.waitForSelector('#vault-register-master-password', { visible: true, timeout: 20000 }).then(() => 'register')
  ]);
  if (flow === 'register') {
    // Build integrado: a password principal faz parte do registo (com a declaração de que a Web não tem kit do cofre).
    if (rec) { await rec.prepare(); await rec.cue('Define a password principal do cofre. É diferente da password da conta e ninguém a consegue recuperar por ti.', 'Set the vault master password. It differs from the account password and nobody can recover it for you.', 5); }
    const typeIn = (selector, text) => rec ? rec.type(selector, text, { delay: 45 }) : page.type(selector, text);
    await typeIn('#vault-register-master-password', MASTER);
    await typeIn('#vault-register-master-password-confirm', MASTER);
    if (stills) await shot(page, 'web-criar-cofre-pt-PT-1280.webp');
    if (rec) { await rec.cue('Marca que percebes que a Web não tem kit de recuperação do cofre e prime «Continuar».', 'Tick that you understand the Web has no vault recovery kit and press “Continue”.', 5); await rec.click('#vault-register-loss-ack', { after: .8 }); await rec.click('[data-vault-register-master] button[type=submit]', { after: 1.4 }); }
    else { await page.click('#vault-register-loss-ack'); await page.click('[data-vault-register-master] button[type=submit]'); }
    await page.waitForFunction(() => document.body.innerText.includes('Dados do cofre carregados') || [...document.querySelectorAll('[data-vault-passkey-skip]')].some(element => element.offsetParent), { timeout: 60000 });
    if (await page.evaluate(() => [...document.querySelectorAll('[data-vault-passkey-skip]')].some(element => element.offsetParent))) { if (rec) await rec.click('[data-vault-passkey-skip]', { after: 1 }); else await page.click('[data-vault-passkey-skip]'); }
    await sleep(800);
    return;
  }
  if (rec) { await rec.prepare(); await rec.cue('Define a password principal do cofre. É diferente da password da conta e ninguém a consegue recuperar por ti.', 'Set the vault master password. It differs from the account password and nobody can recover it for you.', 5); }
  const type = (selector, text) => rec ? rec.type(selector, text, { chunk: 4 }) : page.type(selector, text);
  await type('#vault-local-create-password', MASTER);
  await type('#vault-local-create-confirm', MASTER);
  if (stills) await shot(page, 'web-criar-cofre-pt-PT-1280.webp');
  if (await page.$('#vault-local-loss-ack')) { // build integrado: declaração obrigatória de que a Web não tem kit do cofre
    if (rec) await rec.click('#vault-local-loss-ack', { after: .8 }); else await page.click('#vault-local-loss-ack');
  }
  if (rec) await rec.click('[data-vault-local-create-button]', { after: 1.2 }); else await page.click('[data-vault-local-create-button]');
  await page.waitForFunction(() => document.body.innerText.includes('Dados do cofre carregados') || [...document.querySelectorAll('[data-vault-passkey-skip]')].some(element => element.offsetParent), { timeout: 40000 }).catch(async error => { console.log('Sem cofre aberto:', page.url(), (await pageText(page)).slice(0, 800)); throw error; });
  await sleep(800);
}

async function stills() {
  const { browser, page } = await open({ width: 1280, height: 900 });
  const cdp = await page.createCDPSession();
  await cdp.send('WebAuthn.enable');
  await cdp.send('WebAuthn.addVirtualAuthenticator', { options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true } });
  const email = `ajuda.${Date.now()}@exemplo.pt`;
  await registerAccount(page, { email, stills: true });
  await createVault(page, { stills: true });
  console.log('após criar o cofre:', page.url(), (await pageText(page)).slice(0, 500));
  if (await page.evaluate(() => [...document.querySelectorAll('[data-vault-passkey-skip]')].some(element => element.offsetParent))) {
    await shot(page, 'web-passkey-oferta-pt-PT-1280.webp');
    await page.click('[data-vault-passkey-skip]');
    await sleep(1500);
  }
  // Tutorial «Primeiros passos» do cofre Web: uma captura por passo.
  for (let step = 1; step <= 6; step++) {
    const dialog = await page.evaluate(() => { const element = [...document.querySelectorAll('[role=dialog], dialog')].find(item => item.offsetParent || item.open); return element ? element.innerText.replace(/\n+/g, ' | ') : null; });
    if (!dialog) break;
    console.log('tutorial', step, dialog.slice(0, 300));
    await shot(page, `web-primeiros-passos-${step}-pt-PT-1280.webp`);
    const next = await page.evaluateHandle(() => [...document.querySelectorAll('[role=dialog] button, dialog button')].find(button => button.offsetParent && /Agora não|Seguinte|Concluir|Continuar/.test(button.textContent)));
    if (!next.asElement()) break;
    await next.asElement().click(); await sleep(900);
  }
  await page.evaluate(() => [...document.querySelectorAll('[role=dialog] button, dialog button')].find(button => button.offsetParent && /Saltar|Fechar|Concluir/.test(button.textContent))?.click());
  await sleep(700);
  await shot(page, 'web-cofre-novo-pt-PT-1280.webp');
  for (const entry of sampleEntries) await createEntry(page, entry);
  await page.evaluate(() => document.querySelector('[data-vault-drawer-close]')?.click()); await sleep(500);
  await shot(page, 'web-cofre-com-passwords-pt-PT-1280.webp');
  // Notas
  await nav(page, 'Notas'); await sleep(900);
  await shot(page, 'web-notas-vazio-pt-PT-1280.webp');
  await page.click('[data-vault-new]'); await sleep(1200);
  await page.type('#vault-note-form-title', 'Lista de compras (exemplo)');
  const editor = await page.$('#vault-note-live');
  if (editor) { await editor.click(); await page.keyboard.type('## Esta semana'); await page.keyboard.press('Enter'); await page.keyboard.type('- pão'); await page.keyboard.press('Enter'); await page.keyboard.type('leite'); await page.keyboard.press('Enter'); await page.keyboard.press('Enter'); await page.keyboard.type('Texto com **negrito** de exemplo.'); } else console.log('sem editor contenteditable');
  await sleep(600);
  await shot(page, 'web-nota-editor-pt-PT-1280.webp');
  await page.click('[data-vault-note-form-save]'); await sleep(1500);
  await shot(page, 'web-nota-guardada-pt-PT-1280.webp');
  // Documentos
  await nav(page, 'Documentos'); await sleep(900);
  await shot(page, 'web-documentos-vazio-pt-PT-1280.webp');
  const sample = path.join(work, 'Contrato-exemplo.pdf');
  await writeFile(sample, minimalPdf('Documento de exemplo para a Ajuda do PocketVault. Todos os dados são fictícios.'));
  const upload = await page.$('[data-vault-document-upload-input]');
  await upload.uploadFile(sample); await sleep(3500);
  console.log('documentos:', (await pageText(page)).slice(0, 500));
  await shot(page, 'web-documento-guardado-pt-PT-1280.webp');
  // Conta e definições
  await page.goto(`${base}/account`, { waitUntil: 'networkidle0' }); await sleep(2500);
  console.log('conta:', (await pageText(page)).slice(0, 3500));
  console.log('botões:', await page.evaluate(() => [...document.querySelectorAll('main button, main input')].map(e => e.tagName + '#' + e.id + '[' + [...e.attributes].filter(a => a.name.startsWith('data-')).map(a => a.name).join(',') + ']' + e.textContent.trim().slice(0, 22)).join(' ; ')));
  await shot(page, 'web-conta-definicoes-pt-PT-1280.webp');
  await page.evaluate(() => [...document.querySelectorAll('h2, h3')].find(heading => heading.textContent.trim() === 'Segurança')?.scrollIntoView());
  await sleep(500);
  await shot(page, 'web-conta-seguranca-pt-PT-1280.webp');
  // Telemóvel: o mesmo cofre num ecrã de 390 px.
  await page.setViewport({ width: 390, height: 844, deviceScaleFactor: 1, isMobile: true, hasTouch: true });
  await page.goto(`${base}/vault`, { waitUntil: 'networkidle0' }); await sleep(1500);
  console.log('móvel:', (await pageText(page)).slice(0, 300));
  await shot(page, 'web-movel-bloqueado-pt-PT-390.webp', { width: 390 });
  await page.type('#vault-master-password', MASTER);
  await page.click('[data-vault-unlock]');
  await page.waitForFunction(() => document.body.innerText.includes('Dados do cofre carregados'), { timeout: 40000 });
  await sleep(1200);
  await shot(page, 'web-movel-cofre-pt-PT-390.webp', { width: 390 });
  await browser.close();
}

/** Escreve no editor de notas (contenteditable) com fotogramas pelo meio. */
async function typeInEditor(rec, page, text, chunk = 3) {
  await rec.click('#vault-note-live', { after: .3 });
  for (let index = 0; index < text.length; index += chunk) {
    for (const character of text.slice(index, index + chunk)) character === '\n' ? await page.keyboard.press('Enter') : await page.keyboard.type(character);
    await rec.frame(.12);
  }
  await rec.hold(.6);
}
const dismissTutorial = async page => { await page.evaluate(() => [...document.querySelectorAll('[role=dialog] button, dialog button')].find(button => button.offsetParent && /Saltar/.test(button.textContent))?.click()); await sleep(700); };

async function videos() {
  const { browser, page } = await open({ width: 1280, height: 900 });
  const email = `ajuda.${Date.now()}@exemplo.pt`;
  let rec = new LiveRecorder(page, 'conta');
  const { secret } = await registerAccount(page, { email, rec });
  await createVault(page, { rec });
  await rec.cue('Pronto: o cofre abre vazio, à espera da tua primeira password.', 'Done: the vault opens empty, ready for your first password.', 3.4);
  await rec.hold(2.2);
  await rec.finish({ base: 'web-criar-conta' });
  await dismissTutorial(page);

  rec = new LiveRecorder(page, 'notas'); await rec.prepare();
  await nav(page, 'Notas'); await sleep(800); await rec.hold(1.1);
  await rec.cue('Em «Notas», prime «Nova nota».', 'Under “Notes”, press “New note”.', 2.4);
  await rec.click('[data-vault-new]', { after: 1 });
  await rec.cue('Dá um título e escreve em Markdown: «## » faz um título e «- » faz uma lista.', 'Give it a title and write in Markdown: “## ” makes a heading and “- ” makes a list.', 4.4);
  await rec.type('#vault-note-form-title', 'Lista de compras (exemplo)', { chunk: 4 });
  await typeInEditor(rec, page, '## Esta semana\n- pão\nleite\n\nTexto com **negrito** de exemplo.');
  await rec.cue('Prime «Guardar». A nota fica cifrada no cofre.', 'Press “Save”. The note is stored encrypted in the vault.', 3.2);
  await rec.click('[data-vault-note-form-save]', { after: 2 });
  await rec.finish({ base: 'web-notas' });


  // Gerador de passwords no formulário «Nova password» (cofre Web).
  rec = new LiveRecorder(page, 'gerador'); await rec.prepare();
  await nav(page, 'Passwords'); await sleep(800); await rec.hold(1);
  await rec.cue('Em «Passwords», prime «Nova password».', 'Under “Passwords”, press “New password”.', 2.6);
  await rec.click('[data-vault-new]', { after: 1 });
  await rec.type('#vault-entry-form-name', 'Biblioteca Municipal (exemplo)', { delay: 45 });
  await rec.cue('Ao lado do campo da password, prime «Gerar»: a password é criada no teu browser e nada é enviado para a Internet.', 'Next to the password field, press “Generate”: the password is created in your browser and nothing is sent to the Internet.', 5);
  await rec.click('[data-vault-entry-form-generate]', { after: 1.2 });
  await rec.cue('O olho mostra a password gerada (aqui é só um exemplo).', 'The eye icon shows the generated password (just an example here).', 3.4);
  await rec.click('[data-vault-entry-form-password-reveal]', { after: 1.6 }).catch(() => {});
  await rec.cue('Não gostas desta? Prime «Gerar» outra vez para criar outra.', 'Not happy with it? Press “Generate” again for another.', 3.6);
  await rec.click('[data-vault-entry-form-generate]', { after: 1.6 });
  await rec.cue('Prime «Guardar» para a manter no cofre, ou feche o formulário para a descartar.', 'Press “Save” to keep it in the vault, or close the form to discard it.', 4);
  await rec.hold(.5);
  await rec.finish({ base: 'web-gerador' });
  const clickVisible = (label, scope = 'button') => page.evaluate(wanted => { const found = [...document.querySelectorAll('button')].filter(b => b.offsetParent && b.textContent.trim() === wanted); found.at(-1)?.click(); return found.length; }, label);
  const dialogOpen = () => page.evaluate(() => [...document.querySelectorAll('h1,h2,h3,[role=dialog]')].some(e => e.offsetParent && /Alterações por guardar/.test(e.textContent)));
  for (let i = 0; i < 5; i++) { if (await dialogOpen()) { await clickVisible('Continuar'); await sleep(900); } else if (await page.$eval('[data-vault-entry-form-save]', e => !!e.offsetParent).catch(() => false)) { await clickVisible('Cancelar'); await sleep(900); } else break; }
  await sleep(1000);

  // Editor Markdown das notas e atalhos do editor.
  rec = new LiveRecorder(page, 'editor'); await rec.prepare();
  await nav(page, 'Notas'); await sleep(800);
  if (await dialogOpen()) { await clickVisible('Continuar'); await sleep(900); await nav(page, 'Notas'); await sleep(800); }
  await rec.hold(1);
  await rec.cue('Em «Notas», abre «Nova nota». O editor tem uma barra com as ações mais usadas.', 'Under “Notes”, open “New note”. The editor has a bar with the most-used actions.', 4.4);
  await rec.click('[data-vault-new]', { after: 1 });
  await rec.type('#vault-note-form-title', 'Guia rápido (exemplo)', { delay: 45 });
  await rec.cue('Escreve em Markdown ou usa a barra: títulos, listas, negrito e ligações.', 'Write in Markdown or use the bar: headings, lists, bold and links.', 4.4);
  await typeInEditor(rec, page, ['## Notas de exemplo', '- primeira ideia', 'segunda ideia', '', 'Texto com **negrito**.'].join(String.fromCharCode(10)));
  await rec.cue('O botão de atalhos mostra as combinações de teclado do editor.', 'The shortcuts button lists the editor’s keyboard shortcuts.', 4.2);
  const shortcutsButton = await page.evaluateHandle(() => [...document.querySelectorAll('[data-vault-note-editor-toolbar] button, #vault-note-form button')].find(button => button.offsetParent && /atalhos/i.test((button.getAttribute('aria-label') || '') + ' ' + button.title + ' ' + button.textContent)));
  if (shortcutsButton.asElement()) { await rec.clickHandle(shortcutsButton.asElement(), { after: 3.2 }); await page.keyboard.press('Escape'); await rec.hold(.8); }
  await rec.finish({ base: 'web-editor-markdown' });
  await page.evaluate(() => [...document.querySelectorAll('[data-vault-note-form-cancel], [data-vault-drawer-close-note]')].find(button => button.offsetParent)?.click()); await sleep(900);

  rec = new LiveRecorder(page, 'documentos'); await rec.prepare();
  await nav(page, 'Documentos'); await sleep(800); await rec.hold(1.1);
  await rec.cue('Em «Documentos», escolhe «Enviar documento» e um ficheiro do computador.', 'Under “Documents”, choose “Upload document” and a file from your computer.', 4);
  const sample = path.join(work, 'Contrato-exemplo.pdf');
  await writeFile(sample, minimalPdf('Documento de exemplo para a Ajuda do PocketVault. Todos os dados são fictícios.'));
  await rec.hold(1.2);
  await (await page.$('[data-vault-document-upload-input]')).uploadFile(sample);
  await sleep(3000);
  await rec.cue('O ficheiro é cifrado no browser antes de sair do computador e fica na lista.', 'The file is encrypted in the browser before it leaves your computer and appears in the list.', 4.4);
  await rec.hold(3);
  await rec.finish({ base: 'web-documentos' });

  rec = new LiveRecorder(page, 'codigos');
  await page.goto(`${base}/account`, { waitUntil: 'networkidle0' }); await sleep(2000);
  await page.evaluate(() => [...document.querySelectorAll('h2, h3')].find(heading => heading.textContent.trim() === 'Segurança')?.scrollIntoView());
  await rec.prepare(); await rec.hold(1.2);
  await rec.cue('Em «Conta», na secção «Segurança», podes gerar códigos de recuperação da conta.', 'Under “Account”, in the “Security” section, you can generate account recovery codes.', 4.2);
  await rec.hold(1);
  await rec.cue('Marca que compreendes que os códigos anteriores deixam de funcionar e escreve o código do Authenticator.', 'Tick that you understand the previous codes stop working and type the Authenticator code.', 5);
  await rec.click('#account-recovery-confirm', { after: .5 });
  for (let attempt = 0; attempt < 2; attempt++) {
    await page.$eval('#account-recovery-totp', input => { input.value = ''; });
    await rec.type('#account-recovery-totp', totp(secret), { chunk: 3 });
    await rec.cue('Prime «Gerar códigos». Guarda os oito códigos fora do computador: não recuperam o cofre.', 'Press “Generate codes”. Keep the eight codes off the computer: they do not recover the vault.', 5);
    await rec.click('[data-account-recovery-generate]', { after: 1.8 });
    if (await page.evaluate(() => document.querySelector('[data-account-recovery-hide]')?.offsetParent)) break;
    rec.cutBegin(); await sleep(30000 - (Date.now() % 30000) + 500); rec.cutEnd();
  }
  await rec.hold(3);
  await rec.finish({ base: 'web-codigos-recuperacao' });

  // Suporte: preenche o formulário mas NÃO envia (laboratório sem email; nada é enviado para fora).
  await page.goto(`${base}/support`, { waitUntil: 'networkidle0' }); await refuseCookies(page);
  rec = new LiveRecorder(page, 'suporte'); await rec.prepare(); await rec.hold(1.2);
  await rec.cue('Em «Suporte», descreve o problema. Não anexes dados do cofre nem escrevas passwords ou códigos.', 'Under “Support”, describe the problem. Do not attach vault data or type passwords or codes.', 5);
  await rec.type('#subject', 'Dúvida sobre o gerador (exemplo)', { delay: 40 });
  await page.select('#category', await page.$eval('#category', select => select.options[1].value)); await rec.hold(.8);
  await rec.cue('Escolhe o tipo de pedido e escreve a mensagem, sem dados confidenciais.', 'Choose the request type and write the message, without confidential data.', 4);
  await rec.type('#comment', 'Mensagem de exemplo para a Ajuda: como altero o comprimento da password gerada?', { delay: 30 });
  await rec.type('#email', 'exemplo@exemplo.pt', { delay: 40 });
  await rec.cue('Indica o email para resposta e prime «Enviar». Aqui paramos antes de enviar: é só uma demonstração.', 'Give the email for the reply and press “Send”. We stop before sending: this is only a demonstration.', 5);
  await rec.hold(1);
  await rec.finish({ base: 'web-suporte' });

  // Avaliação (seis perguntas, sem conta): avança até à segunda pergunta e pára antes de enviar.
  await page.goto(`${base}/feedback`, { waitUntil: 'networkidle0' }); await refuseCookies(page);
  rec = new LiveRecorder(page, 'avaliacao'); await rec.prepare(); await rec.hold(1.2);
  await rec.cue('Em «Avaliar o PocketVault», responde a seis perguntas, sem conta. Começa por dar uma nota de 1 a 5 estrelas.', 'Under “Rate PocketVault”, answer six questions, no account needed. Start with a 1 to 5 star rating.', 5.4);
  await rec.click('label[for="rating-4"]', { after: 1.2 });
  await rec.cue('Prime «Seguinte» para passar à pergunta seguinte. Não incluas passwords, chaves nem códigos.', 'Press “Next” for the next question. Do not include passwords, keys or codes.', 4.6);
  await rec.click('[data-wizard-next]', { after: 1.6 });
  await rec.hold(1.8);
  await rec.finish({ base: 'web-avaliacao' });
  await browser.close();
}

/** Galeria limpa da aplicação Web (PT): tema escuro/claro × computador/telemóvel, PNG com nomes descritivos. Dados fictícios. */
async function gallery() {
  const galleryOut = path.resolve(arg('--gallery-out', path.join(out, 'galeria')));
  await mkdir(galleryOut, { recursive: true });
  const variants = [
    { theme: 'escuro', scheme: 'dark', device: 'computador', viewport: { width: 1440, height: 900 }, mobile: false },
    { theme: 'claro', scheme: 'light', device: 'computador', viewport: { width: 1440, height: 900 }, mobile: false },
    { theme: 'escuro', scheme: 'dark', device: 'telemovel', viewport: { width: 390, height: 844 }, mobile: true },
    { theme: 'claro', scheme: 'light', device: 'telemovel', viewport: { width: 390, height: 844 }, mobile: true }
  ];
  for (const variant of variants) {
    const { browser, page } = await open(variant.viewport, { mobile: variant.mobile });
    const cdp = await page.createCDPSession();
    await cdp.send('WebAuthn.enable');
    await cdp.send('WebAuthn.addVirtualAuthenticator', { options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true } });
    await page.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: variant.scheme }]);
    let counter = 0;
    const snap = async (subject, { full = false } = {}) => {
      counter += 1;
      const file = path.join(galleryOut, `PocketVault-Web-${variant.theme}-${variant.device}-${String(counter).padStart(2, '0')}-${subject}.png`);
      await page.evaluate(() => window.scrollTo(0, 0));
      await sleep(400);
      await page.screenshot({ path: file, fullPage: full });
      console.log('captura', path.basename(file));
    };
    const step = async (name, action) => { try { await action(); } catch (error) { console.log(`FALHOU ${variant.theme}/${variant.device}/${name}:`, String(error.message).split('\n')[0]); } };
    await step('entrada', async () => { await page.goto(`${base}/criar-conta`, { waitUntil: 'networkidle0' }); await refuseCookies(page); await snap('criar-conta'); });
    await step('entrar', async () => { await page.goto(`${base}/entrar`, { waitUntil: 'networkidle0' }); await snap('entrar'); });
    await registerAccount(page, { email: `ajuda.${variant.scheme}.${variant.device}.${Date.now()}@exemplo.pt` });
    await createVault(page, {});
    await step('passkey', async () => { if (await page.evaluate(() => [...document.querySelectorAll('[data-vault-passkey-skip]')].some(element => element.offsetParent))) { await page.click('[data-vault-passkey-skip]'); await sleep(1200); } });
    await step('tutorial', async () => { await dismissTutorial(page); await sleep(700); });
    await step('cofre-vazio', async () => { await snap('cofre-novo'); });
    for (const entry of sampleEntries) await step(`entrada ${entry.name}`, async () => { await createEntry(page, entry); await page.evaluate(() => document.querySelector('[data-vault-drawer-close]')?.click()); await sleep(600); });
    await step('cofre', async () => { await page.evaluate(() => document.querySelector('[data-vault-drawer-close]')?.click()); await sleep(500); await snap('cofre-com-passwords'); });
    await step('gerador', async () => {
      await page.click('[data-vault-new]'); await page.waitForSelector('#vault-entry-form-name', { visible: true }); await sleep(500);
      await page.type('#vault-entry-form-name', 'Conta de exemplo');
      await page.click('[data-vault-entry-form-generate]'); await sleep(600);
      await page.click('[data-vault-entry-form-password-reveal]').catch(() => {}); await sleep(500);
      await snap('gerador-de-passwords');
      await page.evaluate(() => document.querySelector('[data-vault-entry-form-cancel], [data-vault-drawer-close]')?.click()); await sleep(600);
      await page.evaluate(() => [...document.querySelectorAll('button')].filter(button => button.offsetParent && button.textContent.trim() === 'Cancelar').at(-1)?.click()); await sleep(600);
      await page.evaluate(() => [...document.querySelectorAll('button')].filter(button => button.offsetParent && button.textContent.trim() === 'Continuar').at(-1)?.click()); await sleep(600);
    });
    await step('notas', async () => {
      const dialogOpen = () => page.evaluate(() => [...document.querySelectorAll('h1,h2,h3,[role=dialog]')].some(element => element.offsetParent && /Alterações por guardar/.test(element.textContent)));
      const formOpen = () => page.$eval('[data-vault-entry-form-save]', element => !!element.offsetParent).catch(() => false);
      const clickLast = label => page.evaluate(wanted => [...document.querySelectorAll('button')].filter(button => button.offsetParent && button.textContent.trim() === wanted).at(-1)?.click(), label);
      for (let attempt = 0; attempt < 5; attempt++) { if (await dialogOpen()) { await clickLast('Continuar'); await sleep(900); } else if (await formOpen()) { await clickLast('Cancelar'); await sleep(900); } else break; }
      await nav(page, 'Notas'); await sleep(900);
      if (await dialogOpen()) { await clickLast('Continuar'); await sleep(900); await nav(page, 'Notas'); await sleep(900); }
      await page.click('[data-vault-new]'); await sleep(1200);
      await page.type('#vault-note-form-title', 'Lista de compras (exemplo)');
      await page.click('#vault-note-live'); await page.keyboard.type('## Esta semana'); await page.keyboard.press('Enter'); await page.keyboard.type('- pão'); await page.keyboard.press('Enter'); await page.keyboard.type('leite'); await sleep(500);
      await snap('notas-editor-markdown');
      await page.click('[data-vault-note-form-save]'); await sleep(1500);
      await snap('nota-guardada');
    });
    await step('documentos', async () => {
      await nav(page, 'Documentos'); await sleep(900);
      await snap('documentos-vazio');
      const sample = path.join(work, 'Contrato-exemplo.pdf');
      await writeFile(sample, minimalPdf('Documento de exemplo para a Ajuda do PocketVault. Todos os dados são fictícios.'));
      await (await page.$('[data-vault-document-upload-input]')).uploadFile(sample); await sleep(3500);
      await snap('documento-guardado');
    });
    await step('definicoes', async () => { await page.goto(`${base}/account`, { waitUntil: 'networkidle0' }); await sleep(2000); await snap('conta-definicoes'); await snap('conta-definicoes-pagina-completa', { full: true }); });
    await step('seguranca', async () => {
      await page.evaluate(() => [...document.querySelectorAll('h2, h3')].find(heading => heading.textContent.trim() === 'Segurança')?.scrollIntoView()); await sleep(500);
      counter += 1; const file = path.join(galleryOut, `PocketVault-Web-${variant.theme}-${variant.device}-${String(counter).padStart(2, '0')}-conta-seguranca.png`); await page.screenshot({ path: file }); console.log('captura', path.basename(file));
    });
    await step('suporte', async () => { await page.goto(`${base}/support`, { waitUntil: 'networkidle0' }); await sleep(800); await snap('suporte'); });
    await step('avaliacao', async () => { await page.goto(`${base}/feedback`, { waitUntil: 'networkidle0' }); await sleep(800); await snap('avaliacao'); });
    await browser.close();
  }
}

/** Detalhe de uma password (vista e edição), tema escuro, computador e telemóvel; dados fictícios. */
async function detail() {
  const galleryOut = path.resolve(arg('--gallery-out', path.join(out, 'detalhe')));
  await mkdir(galleryOut, { recursive: true });
  const variants = [
    { device: 'computador', viewport: { width: 1440, height: 900 }, mobile: false },
    { device: 'telemovel', viewport: { width: 390, height: 844 }, mobile: true }
  ];
  for (const variant of variants) {
    const { browser, page } = await open(variant.viewport, { mobile: variant.mobile });
    const cdp = await page.createCDPSession();
    await cdp.send('WebAuthn.enable');
    await cdp.send('WebAuthn.addVirtualAuthenticator', { options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true } });
    await page.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'dark' }]);
    if (process.env.PV_DEBUG) { page.on('console', m => console.log('console', m.type(), m.text().slice(0, 200))); page.on('response', r => { if (r.url().includes('/api/')) console.log('http', r.status(), r.request().method(), r.url().replace(base, '')); }); }
    const snap = async (name) => { await sleep(500); const file = path.join(galleryOut, `PocketVault-Web-escuro-${variant.device}-${name}.png`); await page.screenshot({ path: file }); console.log('captura', path.basename(file)); };
    const step = async (name, action) => { try { await action(); } catch (error) { console.log(`FALHOU ${variant.device}/${name}:`, String(error.message).split('\n')[0]); } };
    await page.goto(`${base}/criar-conta`, { waitUntil: 'networkidle0' }); await refuseCookies(page);
    await registerAccount(page, { email: `ajuda.detalhe.${variant.device}.${Date.now()}@exemplo.pt` });
    await createVault(page, {});
    await step('passkey', async () => { if (await page.evaluate(() => [...document.querySelectorAll('[data-vault-passkey-skip]')].some(element => element.offsetParent))) { await page.click('[data-vault-passkey-skip]'); await sleep(1200); } });
    await step('tutorial', async () => { await dismissTutorial(page); await sleep(700); });
    for (const entry of sampleEntries) await step(`entrada ${entry.name}`, async () => { await createEntry(page, entry); await page.evaluate(() => document.querySelector('[data-vault-drawer-close]')?.click()); await sleep(600); });
    await step('lista', async () => { await page.evaluate(() => document.querySelector('[data-vault-drawer-close]')?.click()); await sleep(500); await snap('cofre-barra-inferior-depois'); });
    const openFirst = () => page.evaluate(() => { const row = document.querySelector('[data-vault-list] [role="option"]') ?? document.querySelector('[data-vault-list] button'); row?.click(); return !!row; });
    await step('abrir', async () => { if (!(await openFirst())) throw new Error('sem linhas'); await page.waitForSelector('[data-vault-entry]:not([hidden])', { visible: true }); await sleep(700); });
    // Adiciona notas à entrada (a vista de detalhe mostra-as) e volta ao detalhe.
    await step('notas', async () => {
      await page.click('[data-vault-entry-edit]'); await page.waitForSelector('#vault-entry-form-notes', { visible: true }); await sleep(500);
      await page.type('#vault-entry-form-notes', 'Conta de exemplo. Recuperação por email; rever a password a cada seis meses.');
      await snap('detalhe-02-edicao-com-notas');
      await page.click('[data-vault-entry-form-save]'); await sleep(1200);
    });
    await step('detalhe', async () => { if (!(await page.$('[data-vault-entry]:not([hidden])'))) await openFirst(); await sleep(700); await snap('detalhe-01-vista'); });
    await step('mostrar', async () => { await page.click('[data-vault-reveal]'); await sleep(700); await snap('detalhe-03-password-visivel'); await page.click('[data-vault-reveal]'); await sleep(400); });
    await step('copiar', async () => { await page.click('[data-vault-copy-password]'); await sleep(600); await snap('detalhe-04-copiar-password'); });
    await step('pagina', async () => { await page.evaluate(() => document.querySelector('[data-vault-drawer]')?.scrollTo?.(0, 99999)); await sleep(400); await snap('detalhe-05-fim-do-painel'); });
    await step('armazenamento', async () => {
      // Higiene após uma sessão: nada sensível em Cache Storage, localStorage, sessionStorage nem IndexedDB.
      const report = await page.evaluate(async () => {
        const names = await caches.keys();
        const cached = {};
        for (const name of names) cached[name] = (await (await caches.open(name)).keys()).map(request => new URL(request.url).pathname);
        const registrations = (await navigator.serviceWorker.getRegistrations()).map(r => r.scope);
        const dbs = indexedDB.databases ? (await indexedDB.databases()).map(d => d.name) : [];
        return { cached, local: Object.keys(localStorage), session: Object.keys(sessionStorage), dbs, registrations };
      });
      console.log('ARMAZENAMENTO', variant.device, JSON.stringify(report));
    });
    await browser.close();
  }
}

/** Verifica no browser real o esqueleto do desbloqueio: aparece (>150 ms), não tem dados e sai ao abrir e em erro. */
async function skeletonCheck() {
  const galleryOut = path.resolve(arg('--gallery-out', path.join(out, 'skeleton')));
  await mkdir(galleryOut, { recursive: true });
  const { browser, page } = await open({ width: 1440, height: 900 }, { mobile: false });
  const cdp = await page.createCDPSession();
  await cdp.send('WebAuthn.enable');
  await cdp.send('WebAuthn.addVirtualAuthenticator', { options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true } });
  await page.goto(`${base}/criar-conta`, { waitUntil: 'networkidle0' }); await refuseCookies(page);
  await registerAccount(page, { email: `ajuda.skeleton.${Date.now()}@exemplo.pt` });
  await createVault(page, {});
  await page.evaluate(() => { if ([...document.querySelectorAll('[data-vault-passkey-skip]')].some(element => element.offsetParent)) document.querySelector('[data-vault-passkey-skip]').click(); });
  await sleep(1200); await dismissTutorial(page);
  const probe = () => page.evaluate(() => { const s = document.querySelector('[data-vault-skeleton]'); return { visible: !!s && !s.hidden, text: s ? s.innerText.trim() : null, locked: !document.querySelector('[data-vault-locked]').hidden, content: !document.querySelector('[data-vault-content]').hidden }; });
  const results = {};
  for (const scenario of ['ok', 'wrong']) {
    await page.goto(`${base}/vault`, { waitUntil: 'networkidle0' }); await sleep(1500);
    await cdp.send('Emulation.setCPUThrottlingRate', { rate: 8 });
    await page.type('#vault-master-password', scenario === 'ok' ? MASTER : 'Errada-demo-ficticia-9!');
    await page.click('[data-vault-unlock]');
    let seen = null; let shot = false;
    for (let attempt = 0; attempt < 400; attempt++) {
      const state = await probe();
      if (state.visible && !seen) { seen = state; if (!shot) { shot = true; await page.screenshot({ path: path.join(galleryOut, 'PocketVault-Web-escuro-computador-esqueleto-desbloqueio.png') }); } }
      if (state.content || (seen && state.locked && !state.visible)) break;
      await sleep(40);
    }
    await cdp.send('Emulation.setCPUThrottlingRate', { rate: 1 });
    await sleep(1500);
    results[scenario] = { seen, end: await probe() };
  }
  console.log('RESULTADO', JSON.stringify(results));
  await browser.close();
}

try {
  if (only === 'skeleton') await skeletonCheck();
  else if (only === 'detail') await detail();
  else if (only === 'gallery') await gallery();
  else {
    if (only !== 'videos') await stills();
    if (only !== 'stills') await videos();
  }
} finally {
  await rm(work, { recursive: true, force: true });
}
