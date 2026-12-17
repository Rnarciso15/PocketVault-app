// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera docs/help-portal/media/manifest.json a partir dos ficheiros da pasta (dimensões e duração medidas com o ffprobe do FFmpeg).
// O manifesto é a lista autorizada: o build da Ajuda só aceita imagens e vídeos que estejam aqui.
import { execFile } from 'node:child_process';
import { readdir, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const exec = promisify(execFile);
const media = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../media');
const ffprobe = process.env.FFPROBE_PATH || 'ffprobe';
const probe = async file => JSON.parse((await exec(ffprobe, ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height:format=duration', '-of', 'json', file], { windowsHide: true })).stdout);

const CAPTURED = '2026-12-05';
const REFRESHED = '2026-12-16';
// Capturas renovadas em 2026-12-16: renders WPF reais dos testes de UI (desktop-*) e ecrã do popup da extensão no Chrome 159 (ext-*), com dados sintéticos.
const refreshed = new Set(['desktop-abrir-cofre-pt-PT-1180.webp', 'desktop-confirmar-identidade-pt-PT-1180.webp', 'desktop-lista-passwords-pt-PT-1180.webp', 'desktop-password-copiada-pt-PT-1180.webp', 'desktop-favoritos-pt-PT-1180.webp', 'desktop-pastas-pt-PT-1180.webp', 'desktop-gerador-pt-PT-1180.webp', 'desktop-seguranca-pt-PT-1180.webp', 'desktop-tutorial-passo2-pt-PT-560.webp']);
const videos = [
  { id: 'web-pastas-e-favoritos', kind: 'web-recording', source: 'cofre Web de demonstração (/vault-demo)', title: { 'pt-PT': 'Pastas e favoritos no cofre Web (gravação)', en: 'Folders and favourites in the Web vault (recording)' } },
  { id: 'web-pesquisar-e-copiar', kind: 'web-recording', source: 'cofre Web de demonstração (/vault-demo)', title: { 'pt-PT': 'Pesquisar e copiar uma password no cofre Web (gravação)', en: 'Searching for and copying a password in the Web vault (recording)' } },
  { id: 'web-editar-password', kind: 'web-recording', source: 'cofre Web de demonstração (/vault-demo)', title: { 'pt-PT': 'Editar uma password no cofre Web (gravação)', en: 'Editing a password in the Web vault (recording)' } },
  { id: 'web-bloquear-e-desbloquear', kind: 'web-recording', source: 'cofre Web de demonstração (/vault-demo)', title: { 'pt-PT': 'Bloquear e desbloquear o cofre Web (gravação)', en: 'Locking and unlocking the Web vault (recording)' } },
  { id: 'desktop-primeiros-passos', kind: 'render-sequence', source: 'renders WPF reais dos testes de UI, dados sintéticos', title: { 'pt-PT': 'Desktop: criar uma password e copiá-la (sequência de capturas)', en: 'Desktop: creating a password and copying it (screenshot sequence)' } },
  { id: 'desktop-gerador-favoritos-pastas', kind: 'render-sequence', source: 'renders WPF reais dos testes de UI, dados sintéticos', title: { 'pt-PT': 'Desktop: gerador, favoritos e pastas (sequência de capturas)', en: 'Desktop: generator, favourites and folders (screenshot sequence)' } },
  { id: 'web-criar-conta', kind: 'screen-recording', source: 'gravação real do browser (screencast) sobre o cofre Web local com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Criar a conta e o primeiro cofre no Web (gravação)', en: 'Creating the account and the first vault on the Web (recording)' } },
  { id: 'web-notas', kind: 'screen-recording', source: 'gravação real do browser (screencast) sobre o cofre Web local com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Notas no cofre Web (gravação)', en: 'Notes in the Web vault (recording)' } },
  { id: 'web-editor-markdown', kind: 'screen-recording', source: 'gravação real do browser (screencast) sobre o cofre Web local (build integrado) com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Editor Markdown das notas no cofre Web (gravação real)', en: 'Markdown notes editor in the Web vault (real recording)' } },
  { id: 'web-suporte', kind: 'screen-recording', source: 'gravação real do browser (screencast) sobre o cofre Web local (build integrado) com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Pedir suporte sem partilhar segredos (gravação real)', en: 'Asking for support without sharing secrets (real recording)' } },
  { id: 'web-avaliacao', kind: 'screen-recording', source: 'gravação real do browser (screencast) sobre o cofre Web local (build integrado) com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Avaliar o PocketVault em seis perguntas (gravação real)', en: 'Rating PocketVault in six questions (real recording)' } },
  { id: 'web-documentos', kind: 'screen-recording', source: 'cofre Web local com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Documentos no cofre Web (gravação)', en: 'Documents in the Web vault (recording)' } },
  { id: 'web-codigos-recuperacao', kind: 'screen-recording', source: 'cofre Web local com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Códigos de recuperação e verificação em dois passos no Web (gravação)', en: 'Recovery codes and two-step verification on the Web (recording)' } },
  { id: 'web-gerador', kind: 'screen-recording', source: 'gravação real do browser (screencast) sobre o cofre Web local com base SQL descartável, dados fictícios', title: { 'pt-PT': 'Gerar uma password no cofre Web (gravação real)', en: 'Generating a password in the Web vault (real recording)' } },
  { id: 'app-kit-recuperacao', kind: 'screen-recording', source: 'gravação real do ecrã (gdigrab) da janela do Desktop, perfil de teste descartável, códigos desfocados, dados fictícios', title: { 'pt-PT': 'Desktop: criar o cofre e o kit de recuperação (gravação real)', en: 'Desktop: creating the vault and the recovery kit (real recording)' } },
  { id: 'app-gerador', kind: 'screen-recording', source: 'gravação real do ecrã (gdigrab) da janela do Desktop, perfil de teste descartável, dados fictícios', title: { 'pt-PT': 'Desktop: usar o gerador de passwords (gravação real)', en: 'Desktop: using the password generator (real recording)' } },
  { id: 'app-atalhos', kind: 'screen-recording', source: 'gravação real do ecrã (gdigrab) da janela do Desktop, build com b55d5610, perfil de teste descartável, dados fictícios', title: { 'pt-PT': 'Desktop: lista de atalhos de teclado (gravação real)', en: 'Desktop: keyboard shortcut list (real recording)' } },
  { id: 'app-avaliacao-suporte', kind: 'screen-recording', source: 'gravação real do ecrã (gdigrab) da janela do Desktop, build com b55d5610, perfil de teste descartável, dados fictícios', title: { 'pt-PT': 'Desktop: Sobre, avaliação, suporte e apoio voluntário (gravação real)', en: 'Desktop: About, rating, support and voluntary support (real recording)' } },
  { id: 'app-editor-markdown', kind: 'screen-recording', source: 'gravação real do ecrã (gdigrab) da janela do Desktop, perfil de teste descartável, dados fictícios', title: { 'pt-PT': 'Desktop: editor Markdown das notas (gravação real)', en: 'Desktop: the Markdown notes editor (real recording)' } },
  // Já existia no Guia (marketing/guide/media); a Ajuda reutiliza os mesmos ficheiros.
  { id: 'tutorial-criar-e-copiar-password', kind: 'web-recording', dir: '../../../marketing/guide/media', source: 'cofre Web de demonstração (/vault-demo)', title: { 'pt-PT': 'Criar e copiar uma password no cofre Web (gravação)', en: 'Creating and copying a password in the Web vault (recording)' } }
];

const names = await readdir(media);
const images = [];
for (const name of names.filter(file => file.endsWith('.webp') && !file.endsWith('-poster.webp')).sort()) {
  const info = await probe(path.join(media, name));
  const { width, height } = info.streams[0];
  const external = /^(store|bmc)-/.test(name), logo = name.startsWith('logo-');
  const kind = logo ? 'brand-logo' : external ? 'external-page' : name.startsWith('ext-') ? 'extension-real' : name.startsWith('app-') ? 'desktop-real' : name.startsWith('desktop-') ? 'desktop-render' : 'web-capture';
  const source = logo ? 'logótipo oficial da marca, usado só para identificar o serviço' : external ? 'página pública de terceiros (Microsoft Store ou Buy Me a Coffee), sem dados pessoais, captura de 2026-12-12' : kind === 'extension-real' ? 'captura real do popup da extensão no Chrome 159 (perfil descartável, servidor simulado), dados sintéticos' : kind === 'desktop-real' ? 'captura real da janela do Desktop, perfil de teste descartável, dados fictícios' : kind === 'desktop-render' ? 'render WPF real dos testes de UI, dados sintéticos' : /^web-(registo|criar|conta|cofre|documento|nota|primeiros|codigos|movel)/.test(name) ? 'cofre Web local com base SQL descartável, dados fictícios' : 'cofre Web de demonstração (/vault-demo)';
  images.push({ file: name, width, height, bytes: (await stat(path.join(media, name))).size, kind, source, captured: logo || external ? '2026-12-12' : kind === 'extension-real' || refreshed.has(name) ? REFRESHED : CAPTURED, synthetic: !(logo || external) });
}
const videoEntries = [];
for (const video of videos) {
  const folder = video.dir ? path.resolve(media, video.dir) : media;
  const mp4 = path.join(folder, `${video.id}.mp4`);
  const info = await probe(mp4);
  const { width, height } = info.streams[0];
  videoEntries.push({ id: video.id, base: video.id, dir: video.dir ?? '.', width, height, duration: Math.round(Number(info.format.duration)), kind: video.kind, source: video.source, captured: video.dir ? '2026-11-18' : CAPTURED, title: video.title,
    bytes: { webm: (await stat(path.join(folder, `${video.id}.webm`))).size, mp4: (await stat(mp4)).size } });
}
await writeFile(path.join(media, 'manifest.json'), `${JSON.stringify({ generated: CAPTURED, note: 'Gerado por site/scripts/build-media-manifest.mjs. Imagens e vídeos usam dados sintéticos, exceto os logótipos oficiais e as capturas de páginas públicas de terceiros.', images, videos: videoEntries }, null, 2)}\n`, 'utf8');
console.log(`manifest.json: ${images.length} imagens, ${videoEntries.length} vídeos`);
