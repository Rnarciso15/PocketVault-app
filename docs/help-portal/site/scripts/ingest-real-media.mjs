// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Integra na Ajuda as capturas REAIS da app Desktop (capture-desktop-media.ps1) e do cofre Web (capture-web-account-media.mjs).
// Uso: node scripts/ingest-real-media.mjs --desktop <pasta PNG> --web <pasta de saída web> --out <docs/help-portal/media>
// As «sequências» do Desktop juntam capturas reais da janela, passo a passo, com legendas PT-PT/EN.
import { copyFile, mkdir, mkdtemp, readdir, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { encodeVideo, toWebp, writeCaptions } from './media-lib.mjs';

const arg = (name, fallback = '') => process.argv.includes(name) ? process.argv[process.argv.indexOf(name) + 1] : fallback;
const here = path.dirname(fileURLToPath(import.meta.url));
const desktop = path.resolve(arg('--desktop'));
const web = arg('--web') ? path.resolve(arg('--web')) : '';
const out = path.resolve(arg('--out', path.join(here, '../../media')));
await mkdir(out, { recursive: true });

// Imagens do Desktop: ficheiro de origem -> nome final (app-*). Sem o menu de actualização nem dados reais.
const stills = {
  'desktop-01-criar-cofre': 'app-criar-cofre', 'desktop-02-kit-recuperacao': 'app-kit-recuperacao', 'desktop-03-primeiros-passos': 'app-primeiros-passos',
  'desktop-04-passwords-vazio': 'app-passwords-vazio', 'desktop-05-nova-password-vazia': 'app-nova-password-vazia', 'desktop-06-nova-password-preenchida': 'app-nova-password-preenchida',
  'desktop-07-passwords-lista': 'app-passwords-lista', 'desktop-08-gerador': 'app-gerador', 'desktop-09-notas-vazio': 'app-notas-vazio', 'desktop-10-nota-editor': 'app-nota-editor',
  'desktop-11-nota-guardada': 'app-nota-guardada', 'desktop-12-documentos': 'app-documentos', 'desktop-13-importar-origem': 'app-importar-origem', 'desktop-14-importar-ficheiro': 'app-importar-ficheiro',
  'desktop-15-importar-confirmar': 'app-importar-ficheiro-escolhido', 'desktop-16-importar-resultado': 'app-importar-confirmar', 'desktop-17-backups-vazio': 'app-backups-vazio',
  'desktop-18-backups-criado': 'app-backups-criado', 'desktop-19-definicoes-geral': 'app-definicoes-geral', 'desktop-20-seguranca': 'app-seguranca', 'desktop-21-autenticador': 'app-autenticador', 'desktop-22-sobre': 'app-sobre'
};
for (const [source, target] of Object.entries(stills)) {
  await toWebp(path.join(desktop, `${source}.png`), path.join(out, `${target}-pt-PT-1180.webp`), { width: 1180, quality: 80 });
  console.log('imagem', target);
}

const hold = 4;
const sequences = [
  { base: 'app-criar-cofre-passo-a-passo', frames: [
    ['desktop-01-criar-cofre', 'Na primeira abertura, escolhe a password principal e repete-a.', 'On first launch, pick your master password and repeat it.'],
    ['desktop-02-kit-recuperacao', 'O cofre é criado e o PocketVault mostra a chave de recuperação uma única vez: guarda-a fora do computador.', 'The vault is created and PocketVault shows the recovery key only once: store it away from the computer.'],
    ['desktop-03-primeiros-passos', 'Um tutorial curto de seis passos ajuda nos primeiros passos. Podes saltá-lo.', 'A short six-step tutorial helps you get started. You can skip it.'],
    ['desktop-04-passwords-vazio', 'O cofre está pronto e vazio: adiciona a primeira password ou importa de outro gestor.', 'The vault is ready and empty: add your first password or import from another manager.']] },
  { base: 'app-guardar-password', frames: [
    ['desktop-05-nova-password-vazia', 'Em «Passwords», prime «Nova password».', 'Under “Passwords”, press “New password”.'],
    ['desktop-06-nova-password-preenchida', 'Preenche o nome, o utilizador, a password e o site. Dados fictícios neste exemplo.', 'Fill in the name, user, password and site. Fictional data in this example.'],
    ['desktop-07-passwords-lista', 'Prime «Guardar»: a password aparece na lista e o PocketVault confirma.', 'Press “Save”: the password appears in the list and PocketVault confirms.'],
    ['desktop-08-gerador', 'O gerador cria passwords fortes neste computador, sem enviar nada para a Internet.', 'The generator makes strong passwords on this computer, sending nothing to the Internet.']] },
  { base: 'app-importar-csv', frames: [
    ['desktop-13-importar-origem', 'Em «Importar», escolhe de onde vêm as passwords.', 'Under “Import”, choose where the passwords come from.'],
    ['desktop-14-importar-ficheiro', 'Escolhe o ficheiro CSV exportado pelo outro gestor.', 'Choose the CSV file exported by the other manager.'],
    ['desktop-15-importar-confirmar', 'O ficheiro é lido uma vez e não é copiado. Prime «Continuar».', 'The file is read once and not copied. Press “Continue”.'],
    ['desktop-16-importar-resultado', 'Confirma o que vai ser importado e conclui. Depois, apaga o CSV.', 'Confirm what will be imported and finish. Then delete the CSV.']] },
  { base: 'app-backup', frames: [
    ['desktop-17-backups-vazio', 'Em «Backups» vês as cópias de segurança deste computador.', 'Under “Backups” you see this computer’s backups.'],
    ['desktop-18-backups-criado', 'Prime «Criar backup»: a nova cópia aparece na lista. «Restaurar» só se usa depois de confirmar.', 'Press “Create backup”: the new copy appears in the list. “Restore” is only used after confirming.']] }
];
const work = await mkdtemp(path.join(tmpdir(), 'pv-help-real-'));
try {
  for (const sequence of sequences) {
    const frames = []; const cues = []; let elapsed = 0;
    for (const [index, [file, pt, en]] of sequence.frames.entries()) {
      const target = path.join(work, `${sequence.base}-${index}.webp`);
      await toWebp(path.join(desktop, `${file}.png`), target, { width: 1180, quality: 90 });
      frames.push({ file: target, seconds: hold }); cues.push({ start: elapsed, end: elapsed + hold, pt, en }); elapsed += hold;
    }
    await writeCaptions({ outDir: out, base: sequence.base, cues });
    console.log('sequência', sequence.base, await encodeVideo({ frames, outDir: out, base: sequence.base, width: 960, posterFile: frames[0].file, fps: 8 }));
  }
} finally { await rm(work, { recursive: true, force: true }); }

if (web) {
  for (const name of await readdir(web)) {
    if (/^web-.*\.(webp|mp4|webm|vtt)$/.test(name) && !name.startsWith('web-passkey-oferta')) { await copyFile(path.join(web, name), path.join(out, name)); }
  }
  console.log('web copiado');
}
