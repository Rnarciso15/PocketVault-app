// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Prepara as imagens e as sequências do Desktop (WPF) para a Ajuda a partir dos renders REAIS dos testes de UI, com dados sintéticos.
//
// Como obter os renders (nenhum ecrã do Desktop instalado é gravado):
//   $env:POCKETVAULT_TEST_RENDER_DIR = '<pasta>'
//   dotnet test tests/PocketVault.UnitTests --configuration Release -m:1 --filter "FullyQualifiedName~PresentationTests|FullyQualifiedName~EntriesRenderTests|..."
// Uso: node scripts/prepare-desktop-media.mjs --renders <pasta dos PNG> --out <docs/help-portal/media>
//
// As «sequências» são apresentações de capturas reais com legendas: não são uma gravação da aplicação em execução.
import { mkdir, mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { encodeVideo, toWebp, writeCaptions } from './media-lib.mjs';

const arg = (name, fallback) => process.argv.includes(name) ? process.argv[process.argv.indexOf(name) + 1] : fallback;
const here = path.dirname(fileURLToPath(import.meta.url));
const renders = path.resolve(arg('--renders', ''));
const out = path.resolve(arg('--out', path.join(here, '../../media')));
const guideMedia = path.resolve(here, '../../../../marketing/guide/media');
await mkdir(out, { recursive: true });
// STILL_WIDTH=2000 aproveita renders a 2x (POCKETVAULT_TEST_RENDER_SCALE=2) para imagens mais nítidas; o nome do ficheiro mantém o sufixo -1180.
const stillWidth = Number(process.env.STILL_WIDTH ?? 1180);
const work = await mkdtemp(path.join(tmpdir(), 'pv-help-desktop-'));

// [ficheiro de origem, nome final]. Só renders sem caminhos reais nem dados pessoais (verificados um a um).
const stills = [
  ['Bloqueado-Desbloquear-normal.png', 'desktop-abrir-cofre-pt-PT-1180.webp'],
  ['Bloqueado-Mfa-normal.png', 'desktop-confirmar-identidade-pt-PT-1180.webp'],
  ['Entradas-normal.png', 'desktop-lista-passwords-pt-PT-1180.webp'],
  ['EditorEditar-normal.png', 'desktop-editar-password-pt-PT-1180.webp'],
  ['DetalheCopiado-normal.png', 'desktop-password-copiada-pt-PT-1180.webp'],
  ['Favoritos-normal.png', 'desktop-favoritos-pt-PT-1180.webp'],
  ['Pastas-normal.png', 'desktop-pastas-pt-PT-1180.webp'],
  ['Documentos-normal.png', 'desktop-documentos-pt-PT-1180.webp'],
  ['Gerador-normal.png', 'desktop-gerador-pt-PT-1180.webp'],
  ['GeradorAvancado-normal.png', 'desktop-gerador-opcoes-pt-PT-1180.webp'],
  ['Importar-origem-normal.png', 'desktop-importar-origem-pt-PT-1180.webp'],
  ['Importar-resultado-normal.png', 'desktop-importar-resultado-pt-PT-1180.webp'],
  ['Seguranca-ligada-normal.png', 'desktop-verificacao-dois-passos-pt-PT-1180.webp']
];
for (const [source, target] of stills) {
  await toWebp(path.join(renders, source), path.join(out, target), { width: stillWidth, quality: stillWidth > 1180 ? 92 : 80 });
  console.log('imagem', target);
}

const hold = 4.2;
const sequences = [
  {
    base: 'desktop-primeiros-passos',
    frames: [
      { file: path.join(guideMedia, 'desktop-criar-cofre-pt-PT-1180.webp'), pt: 'Na primeira vez, o PocketVault pede uma password principal para criar o cofre.', en: 'The first time, PocketVault asks you for a master password to create the vault.' },
      { file: path.join(renders, 'Entradas-normal.png'), pt: 'Depois de abrir o cofre, as tuas passwords ficam em «Passwords». Prime «Nova password».', en: 'Once the vault is open, your passwords live under “Passwords”. Press “New password”.' },
      { file: path.join(renders, 'EditorNovo-normal.png'), pt: 'Preenche o nome, o utilizador e a password (ou usa «Gerar») e guarda.', en: 'Fill in the name, user and password (or use “Generate”) and save.' },
      { file: path.join(renders, 'Detalhe-normal.png'), pt: 'Seleciona a password na lista para ver o detalhe.', en: 'Select the password in the list to see its details.' },
      { file: path.join(renders, 'DetalheCopiado-normal.png'), pt: '«Copiar password» copia-a e avisa que a área de transferência é limpa passado algum tempo.', en: '“Copy password” copies it and tells you the clipboard is cleared after a while.' }
    ]
  },
  {
    base: 'desktop-gerador-favoritos-pastas',
    frames: [
      { file: path.join(renders, 'Gerador-normal.png'), pt: 'O gerador cria passwords fortes neste computador: escolhe o comprimento e os tipos de caracteres.', en: 'The generator makes strong passwords on this computer: pick the length and character types.' },
      { file: path.join(renders, 'GeradorAvancado-normal.png'), pt: 'Em «Mais opções» podes evitar caracteres parecidos ou fixar um comprimento exato.', en: 'Under “More options” you can avoid look-alike characters or set an exact length.' },
      { file: path.join(renders, 'Favoritos-normal.png'), pt: 'As passwords com estrela aparecem em «Favoritos».', en: 'Passwords you starred show up under “Favourites”.' },
      { file: path.join(renders, 'Pastas-normal.png'), pt: 'Em «Pastas» vês as passwords agrupadas. Uma pasta nasce quando guardas uma password com um nome novo no campo «Pasta».', en: 'Under “Folders” you see passwords grouped. A folder is created when you save a password with a new name in the “Folder” field.' }
    ]
  }
];

try {
  for (const sequence of sequences) {
    const frames = [];
    const cues = [];
    let elapsed = 0;
    for (const [index, item] of sequence.frames.entries()) {
      const png = path.join(work, `${sequence.base}-${index}.png`);
      await toWebp(item.file, png.replace(/\.png$/, '.webp'), { width: 1180, quality: 90 });
      frames.push({ file: path.join(work, `${sequence.base}-${index}.webp`), seconds: hold });
      cues.push({ start: elapsed, end: elapsed + hold, pt: item.pt, en: item.en });
      elapsed += hold;
    }
    await writeCaptions({ outDir: out, base: sequence.base, cues });
    const sizes = await encodeVideo({ frames, outDir: out, base: sequence.base, width: 960, posterFile: frames[0].file, fps: 8 });
    console.log('sequência', sequence.base, `${elapsed.toFixed(1)} s`, sizes);
  }
} finally {
  await rm(work, { recursive: true, force: true });
}
