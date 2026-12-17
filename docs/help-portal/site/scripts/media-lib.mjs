// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Ferramentas partilhadas para gerar os vídeos e as imagens da Ajuda: juntar fotogramas num vídeo (WebM + MP4), poster e legendas WebVTT.
// Usa o FFmpeg instalado na máquina (não é uma dependência do repositório) e não envia nada para fora.
import { execFile } from 'node:child_process';
import { mkdir, readFile, rm, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { promisify } from 'node:util';

const exec = promisify(execFile);
export const ffmpegBinary = process.env.FFMPEG_PATH || 'ffmpeg';

export async function ffmpeg(args) {
  await exec(ffmpegBinary, ['-loglevel', 'error', '-y', ...args], { windowsHide: true, maxBuffer: 1 << 26 });
}

/** Converte um PNG para WebP otimizado; sem metadados. `width` opcional reduz a largura (nunca amplia). */
export async function toWebp(input, output, { width, quality = 82 } = {}) {
  const scale = width ? ['-vf', `scale='min(${width},iw)':-2:flags=lanczos`] : [];
  await ffmpeg(['-i', input, ...scale, '-c:v', 'libwebp', '-quality', String(quality), '-compression_level', '6', '-map_metadata', '-1', output]);
}

const stamp = seconds => {
  const total = Math.max(0, seconds);
  const hours = Math.floor(total / 3600), minutes = Math.floor((total % 3600) / 60), secs = total % 60;
  return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}:${secs.toFixed(3).padStart(6, '0')}`;
};

/** cues: [{ start, end, text }] em segundos. */
export function webVtt(cues) {
  return `WEBVTT\n\n${cues.map((cue, index) => `${index + 1}\n${stamp(cue.start)} --> ${stamp(cue.end)}\n${cue.text}\n`).join('\n')}`;
}

/**
 * frames: [{ file, seconds }] (PNG). Gera <base>.webm, <base>.mp4 e <base>-poster.webp em `outDir`.
 * Sem áudio. Tamanho-alvo: bem abaixo de 1 MB por ficheiro.
 */
export async function encodeVideo({ frames, outDir, base, width = 960, posterFile, fps = 12 }) {
  await mkdir(outDir, { recursive: true });
  const listFile = path.join(path.dirname(frames[0].file), `${base}.concat.txt`);
  const escaped = file => file.replaceAll('\\', '/').replaceAll("'", "'\\''");
  const lines = frames.map(frame => `file '${escaped(frame.file)}'\nduration ${frame.seconds.toFixed(3)}`);
  lines.push(`file '${escaped(frames.at(-1).file)}'`);
  await writeFile(listFile, `${lines.join('\n')}\n`, 'utf8');
  const filter = `fps=${fps},scale=${width}:-2:flags=lanczos,format=yuv420p`;
  await ffmpeg(['-f', 'concat', '-safe', '0', '-i', listFile, '-vf', filter, '-an', '-c:v', 'libvpx-vp9', '-crf', '38', '-b:v', '0', '-row-mt', '1', '-deadline', 'good', '-cpu-used', '2', path.join(outDir, `${base}.webm`)]);
  await ffmpeg(['-f', 'concat', '-safe', '0', '-i', listFile, '-vf', filter, '-an', '-c:v', 'libx264', '-profile:v', 'main', '-crf', '30', '-preset', 'slow', '-movflags', '+faststart', path.join(outDir, `${base}.mp4`)]);
  await toWebp(posterFile ?? frames.at(-1).file, path.join(outDir, `${base}-poster.webp`), { width, quality: 80 });
  await rm(listFile, { force: true });
  const sizes = {};
  for (const extension of ['webm', 'mp4']) sizes[extension] = (await stat(path.join(outDir, `${base}.${extension}`))).size;
  return sizes;
}

/** Duração total (s) a partir dos fotogramas. */
export const totalSeconds = frames => frames.reduce((sum, frame) => sum + frame.seconds, 0);

/** Acrescenta as legendas pt-PT e en ao disco. cues: [{ start, end, pt, en }] */
export async function writeCaptions({ outDir, base, cues }) {
  await writeFile(path.join(outDir, `${base}.pt-PT.vtt`), webVtt(cues.map(cue => ({ start: cue.start, end: cue.end, text: cue.pt }))), 'utf8');
  await writeFile(path.join(outDir, `${base}.en.vtt`), webVtt(cues.map(cue => ({ start: cue.start, end: cue.end, text: cue.en }))), 'utf8');
}

/** Analisa um WebVTT simples e devolve os textos das legendas (para a transcrição acessível). */
export async function readVttTexts(file) {
  const raw = (await readFile(file, 'utf8')).replace(/\r\n/g, '\n');
  return raw.split(/\n\n+/).slice(1).map(block => block.split('\n').filter(line => line && !/^\d+$/.test(line) && !line.includes('-->')).join(' ')).filter(Boolean);
}
