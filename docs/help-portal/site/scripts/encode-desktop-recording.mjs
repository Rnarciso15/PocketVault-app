// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Codifica uma gravação REAL do Desktop (gdigrab + timeline.json de desktop-lib.ps1): corta as esperas, desfoca as zonas
// sensíveis, escreve MP4/WebM, poster WebP e legendas PT-PT/EN sincronizadas.
// Uso: node encode-desktop-recording.mjs <pasta com *.raw.mp4 e *.timeline.json> <pasta de saída> [nome ...]
import { readFile, readdir, stat, mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { ffmpeg, toWebp, writeCaptions } from './media-lib.mjs';

// O PowerShell 5 grava os textos dos scripts em ANSI (cp1252): repõe o UTF-8 original.
const cp1252 = new Map(); { const decoder = new TextDecoder('windows-1252'); for (let byte = 0; byte < 256; byte++) cp1252.set(decoder.decode(Uint8Array.of(byte)), byte); }
const fixText = text => { if (typeof text !== 'string' || !/[ÃÂâ]/.test(text)) return text; try { const bytes = Uint8Array.from([...text].map(ch => cp1252.get(ch) ?? ch.charCodeAt(0) & 255)); return new TextDecoder('utf-8', { fatal: true }).decode(bytes); } catch { return text; } };
const [inDir, outDir, ...only] = process.argv.slice(2);
await mkdir(outDir, { recursive: true });
const names = (await readdir(inDir)).filter(f => f.endsWith('.timeline.json')).map(f => f.replace('.timeline.json', '')).filter(n => !only.length || only.includes(n));
const pairs = list => { const items = [list].flat(); return Array.isArray(list?.[0]) ? list : (typeof items[0] === 'number' ? [items] : []); };
for (const name of names) {
  const t = JSON.parse((await readFile(path.join(inDir, `${name}.timeline.json`), 'utf8')).replace(/^\uFEFF/, ''));
  const raw = path.join(inDir, `${name}.raw.mp4`);
  const total = t.duration;
  const cuts = pairs(t.cuts).map(([a, b]) => [Math.max(0, a), Math.min(total, b)]).filter(([a, b]) => b > a);
  const blurs = [t.blurs].flat().filter(Boolean);
  const removed = time => cuts.reduce((sum, [a, b]) => sum + Math.max(0, Math.min(time, b) - a), 0);
  const duration = total - cuts.reduce((s, [a, b]) => s + (b - a), 0);
  const cueList = [t.cues].flat().filter(Boolean);
  const cues = cueList.map((c, i) => ({ start: c.t - removed(c.t), end: (i + 1 < cueList.length ? cueList[i + 1].t - removed(cueList[i + 1].t) : duration), pt: fixText(c.pt), en: fixText(c.en) })).filter(c => c.end - c.start > 0.3);
  await writeCaptions({ outDir, base: name, cues });
  // Desfoque: só em regiões conhecidas; cada bloco cobre o intervalo [from, to] do vídeo bruto.
  let chain = '[0:v]'; let label = 0;
  const parts = [];
  for (const b of blurs) {
    const x = Math.max(0, b.x - 6), y = Math.max(0, b.y - 6), w = b.w + 12, h = b.h + 12; label++;
    parts.push(`${chain}split[a${label}][b${label}]`, `[b${label}]crop=${w}:${h}:${x}:${y},scale=${Math.max(2, Math.floor(w / 14))}:${Math.max(2, Math.floor(h / 14))},scale=${w}:${h}:flags=neighbor[c${label}]`, `[a${label}][c${label}]overlay=${x}:${y}:enable='between(t,${b.from},${b.to})'[v${label}]`);
    chain = `[v${label}]`;
  }
  const keep = cuts.length ? "select='" + cuts.map(([a, b]) => 'not(between(t,' + a.toFixed(2) + ',' + b.toFixed(2) + '))').join('*') + "',setpts=N/FRAME_RATE/TB," : '';
  const tail = `fps=30,${keep}scale=1280:-2:flags=lanczos,format=yuv420p`;
  const graph = parts.length ? parts.join(';') + `;${chain}${tail}[out]` : `[0:v]${tail}[out]`;
  const map = ['-filter_complex', graph, '-map', '[out]', '-an'];
  await ffmpeg(['-i', raw, ...map, '-c:v', 'libvpx-vp9', '-crf', '38', '-b:v', '0', '-row-mt', '1', '-deadline', 'good', '-cpu-used', '2', path.join(outDir, `${name}.webm`)]);
  await ffmpeg(['-i', raw, ...map, '-c:v', 'libx264', '-profile:v', 'main', '-crf', '30', '-preset', 'slow', '-movflags', '+faststart', path.join(outDir, `${name}.mp4`)]);
  const poster = path.join(outDir, `${name}.poster.png`);
  await ffmpeg(['-ss', String(Math.min(duration - 0.3, Math.max(1.5, (cues[0]?.start ?? 1) + 2.5))), '-i', path.join(outDir, `${name}.mp4`), '-frames:v', '1', poster]);
  await toWebp(poster, path.join(outDir, `${name}-poster.webp`), { width: 1280, quality: 80 });
  const sizes = { webm: (await stat(path.join(outDir, `${name}.webm`))).size, mp4: (await stat(path.join(outDir, `${name}.mp4`))).size };
  await writeFile(path.join(outDir, `${name}.meta.json`), JSON.stringify({ base: name, duration: Number(duration.toFixed(1)), width: 1280, sizes, live: true, source: 'desktop-gdigrab' }), 'utf8');
  console.log('desktop real', name, duration.toFixed(1) + ' s', sizes, 'blurs', blurs.length, 'cuts', cuts.length);
}
