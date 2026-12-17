// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gráficos SVG simples, sem dependências, renderizados para PNG com o Chrome já instalado (puppeteer-core).
// Paleta: Okabe-Ito (segura para daltonismo); marcas finas, rótulos diretos, fundo branco.
import fs from 'node:fs';
import path from 'node:path';

export const COLORS = { azul: '#0072B2', laranja: '#D55E00', verde: '#009E73', cinza: '#595959', claro: '#E6E6E6', texto: '#1F1F1F' };
const FONT = "font-family=\"Segoe UI, Arial, sans-serif\"";

export const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

export function svgWrap(width, height, inner, { title = '', desc = '' } = {}) {
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}" role="img">` +
    `<title>${esc(title)}</title><desc>${esc(desc)}</desc>` +
    `<rect width="${width}" height="${height}" fill="#fff"/>${inner}</svg>`;
}

export const text = (x, y, s, { size = 22, anchor = 'start', fill = COLORS.texto, weight = 400, rotate = null } = {}) =>
  `<text x="${x}" y="${y}" ${FONT} font-size="${size}" text-anchor="${anchor}" fill="${fill}" font-weight="${weight}"${rotate ? ` transform="rotate(${rotate} ${x} ${y})"` : ''}>${esc(s)}</text>`;

export function legend(items, x, y) {
  let out = '';
  let cx = x;
  for (const it of items) {
    out += marker(cx + 10, y - 7, it.shape ?? 'circle', it.color, 9);
    out += text(cx + 28, y, it.label, { size: 21 });
    cx += 60 + it.label.length * 11.5;
  }
  return out;
}

export function marker(x, y, shape, color, r = 8) {
  switch (shape) {
    case 'square': return `<rect x="${x - r}" y="${y - r}" width="${2 * r}" height="${2 * r}" fill="${color}" stroke="#fff" stroke-width="2"/>`;
    case 'diamond': return `<path d="M${x} ${y - r - 2} L${x + r + 2} ${y} L${x} ${y + r + 2} L${x - r - 2} ${y} Z" fill="${color}" stroke="#fff" stroke-width="2"/>`;
    case 'triangle': return `<path d="M${x} ${y - r - 1} L${x + r + 2} ${y + r} L${x - r - 2} ${y + r} Z" fill="${color}" stroke="#fff" stroke-width="2"/>`;
    default: return `<circle cx="${x}" cy="${y}" r="${r}" fill="${color}" stroke="#fff" stroke-width="2"/>`;
  }
}

const niceMax = (v) => { const p = 10 ** Math.floor(Math.log10(v)); const step = p / 2; return Math.ceil(v / step) * step; };

/** Gráfico de linhas com eixo temporal. series: [{label,color,shape,points:[{date:'YYYY-MM-DD',value}]}] */
export function lineChart({ width = 1600, height = 900, series, yLabel, title, noData = false, yMax = null, ticks = 5 }) {
  const m = { l: 110, r: 360, t: 90, b: 110 };
  const dates = series.flatMap(s => s.points.map(p => Date.parse(p.date)));
  const d0 = Math.min(...dates, Infinity), d1 = Math.max(...dates, -Infinity);
  const max = yMax ?? niceMax(Math.max(...series.flatMap(s => s.points.map(p => p.value)), 1));
  const X = (t) => m.l + ((t - d0) / Math.max(d1 - d0, 1)) * (width - m.l - m.r);
  const Y = (v) => height - m.b - (v / max) * (height - m.t - m.b);
  let g = text(m.l, 44, title, { size: 28, weight: 600 });
  for (let i = 0; i <= ticks; i++) {
    const v = (max / ticks) * i;
    g += `<line x1="${m.l}" x2="${width - m.r}" y1="${Y(v)}" y2="${Y(v)}" stroke="${COLORS.claro}" stroke-width="1"/>`;
    g += text(m.l - 14, Y(v) + 7, Math.round(v).toLocaleString('pt-PT'), { anchor: 'end', size: 20, fill: COLORS.cinza });
  }
  g += text(34, (height) / 2, yLabel, { size: 21, fill: COLORS.cinza, anchor: 'middle', rotate: -90 });
  const days = Math.round((d1 - d0) / 86400000);
  const step = days > 21 ? 7 : days > 7 ? 3 : 1;
  for (let d = 0; d <= days; d += step) {
    const t = d0 + d * 86400000; const dt = new Date(t);
    g += `<line x1="${X(t)}" x2="${X(t)}" y1="${height - m.b}" y2="${height - m.b + 8}" stroke="${COLORS.cinza}"/>`;
    g += text(X(t), height - m.b + 34, `${String(dt.getUTCDate()).padStart(2, '0')}/${String(dt.getUTCMonth() + 1).padStart(2, '0')}`, { anchor: 'middle', size: 20, fill: COLORS.cinza });
  }
  g += `<line x1="${m.l}" x2="${width - m.r}" y1="${height - m.b}" y2="${height - m.b}" stroke="${COLORS.cinza}"/>`;
  for (const s of series) {
    const pts = s.points.map(p => [X(Date.parse(p.date)), Y(p.value)]);
    if (pts.length > 1) g += `<polyline points="${pts.map(p => p.join(',')).join(' ')}" fill="none" stroke="${s.color}" stroke-width="3" stroke-linejoin="round"/>`;
    for (const p of pts) g += marker(p[0], p[1], s.shape, s.color, 7);
    const last = pts[pts.length - 1];
    if (last) g += text(last[0] + 18, last[1] + 7, `${s.label}: ${s.points[s.points.length - 1].value.toLocaleString('pt-PT')}`, { size: 21, weight: 600 });
  }
  g += legend(series.map(s => ({ label: s.label, color: s.color, shape: s.shape })), m.l, height - 28);
  if (noData) g += watermark(width, height);
  return svgWrap(width, height, g, { title, desc: title });
}

export function watermark(width, height, label = 'SEM DADOS — MODELO') {
  return `<g opacity="0.16" transform="rotate(-18 ${width / 2} ${height / 2})">${text(width / 2, height / 2, label, { anchor: 'middle', size: 110, weight: 700, fill: '#000' })}</g>`;
}

/** Barras horizontais agrupadas. groups:[{label, values:[{label,color,value,text?}]}] */
export function hbarChart({ width = 1600, height = 800, groups, title, xLabel, log = false, max = null, valueFmt = (v) => v.toLocaleString('pt-PT'), noData = false, legendItems = null }) {
  const m = { l: 430, r: 150, t: 90, b: 120 };
  const vals = groups.flatMap(g => g.values.map(v => v.value));
  const mx = max ?? (log ? 10 ** Math.ceil(Math.log10(Math.max(...vals, 10))) : niceMax(Math.max(...vals, 1)));
  const mn = log ? 10 ** Math.floor(Math.log10(Math.max(Math.min(...vals.filter(v => v > 0), 1), 1e-3))) : 0;
  const W = width - m.l - m.r;
  const X = (v) => log ? m.l + (Math.log10(Math.max(v, mn)) - Math.log10(mn)) / (Math.log10(mx) - Math.log10(mn)) * W : m.l + (v / mx) * W;
  const rowH = (height - m.t - m.b) / groups.length;
  let g = text(m.l - 400, 44, title, { size: 28, weight: 600 });
  // grelha
  const ticks = log ? Array.from({ length: Math.round(Math.log10(mx) - Math.log10(mn)) + 1 }, (_, i) => mn * 10 ** i) : Array.from({ length: 6 }, (_, i) => (mx / 5) * i);
  for (const t of ticks) {
    g += `<line x1="${X(t)}" x2="${X(t)}" y1="${m.t - 10}" y2="${height - m.b}" stroke="${COLORS.claro}"/>`;
    g += text(X(t), height - m.b + 32, valueFmt(t), { anchor: 'middle', size: 19, fill: COLORS.cinza });
  }
  g += text(m.l + W / 2, height - m.b + 72, xLabel, { anchor: 'middle', size: 21, fill: COLORS.cinza });
  groups.forEach((grp, i) => {
    const y0 = m.t + i * rowH;
    const bh = Math.min(34, (rowH - 26) / grp.values.length);
    g += text(m.l - 18, y0 + rowH / 2 + (grp.sub ? -2 : 7), grp.label, { anchor: 'end', size: 21 });
    if (grp.sub) g += text(m.l - 18, y0 + rowH / 2 + 26, grp.sub, { anchor: 'end', size: 18, fill: COLORS.cinza });
    grp.values.forEach((v, j) => {
      const y = y0 + (rowH - bh * grp.values.length) / 2 + j * bh;
      const w = Math.max(X(v.value) - m.l, 2);
      g += `<rect x="${m.l}" y="${y + 2}" width="${w}" height="${bh - 4}" rx="4" fill="${v.color}"/>`;
      g += text(m.l + w + 12, y + bh / 2 + 7, v.text ?? valueFmt(v.value), { size: 19, fill: COLORS.texto, weight: 600 });
    });
  });
  g += `<line x1="${m.l}" x2="${m.l}" y1="${m.t - 10}" y2="${height - m.b}" stroke="${COLORS.cinza}"/>`;
  if (legendItems) g += legend(legendItems, m.l, height - 24);
  if (noData) g += watermark(width, height);
  return svgWrap(width, height, g, { title, desc: title });
}

/** Barras verticais simples (categorias no eixo X). items:[{label,value,color}] */
export function vbarChart({ width = 1600, height = 800, items, title, yLabel, noData = false, valueFmt = (v) => String(v), yMax = null }) {
  const m = { l: 110, r: 60, t: 90, b: 130 };
  const mx = yMax ?? niceMax(Math.max(...items.map(i => i.value), 1));
  const Y = (v) => height - m.b - (v / mx) * (height - m.t - m.b);
  const slot = (width - m.l - m.r) / items.length;
  let g = text(m.l, 44, title, { size: 28, weight: 600 });
  for (let i = 0; i <= 5; i++) {
    const v = (mx / 5) * i;
    g += `<line x1="${m.l}" x2="${width - m.r}" y1="${Y(v)}" y2="${Y(v)}" stroke="${COLORS.claro}"/>`;
    g += text(m.l - 14, Y(v) + 7, valueFmt(+v.toFixed(2)), { anchor: 'end', size: 20, fill: COLORS.cinza });
  }
  g += text(34, height / 2, yLabel, { size: 21, fill: COLORS.cinza, anchor: 'middle', rotate: -90 });
  items.forEach((it, i) => {
    const bw = Math.min(slot * 0.55, 150);
    const x = m.l + i * slot + (slot - bw) / 2;
    g += `<rect x="${x}" y="${Y(it.value)}" width="${bw}" height="${Math.max(height - m.b - Y(it.value), 0)}" rx="5" fill="${it.color ?? COLORS.azul}"/>`;
    if (!noData) g += text(x + bw / 2, Y(it.value) - 12, valueFmt(it.value), { anchor: 'middle', size: 21, weight: 600 });
    g += text(x + bw / 2, height - m.b + 36, it.label, { anchor: 'middle', size: 21 });
  });
  g += `<line x1="${m.l}" x2="${width - m.r}" y1="${height - m.b}" y2="${height - m.b}" stroke="${COLORS.cinza}"/>`;
  if (noData) g += watermark(width, height);
  return svgWrap(width, height, g, { title, desc: title });
}

/** Caixa com texto multi-linha */
export function box(x, y, w, h, lines, { fill = '#F2F7FB', stroke = COLORS.azul, size = 21, weight = 400, titleWeight = 700, rx = 10 } = {}) {
  let g = `<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${rx}" fill="${fill}" stroke="${stroke}" stroke-width="2"/>`;
  const lh = size * 1.35;
  const total = lines.length * lh;
  lines.forEach((l, i) => { g += text(x + w / 2, y + (h - total) / 2 + lh * (i + 0.8), l, { anchor: 'middle', size, weight: i === 0 ? titleWeight : weight }); });
  return g;
}

export function arrow(x1, y1, x2, y2, { color = COLORS.cinza, dashed = false, label = null, labelDy = -10 } = {}) {
  const a = Math.atan2(y2 - y1, x2 - x1), h = 13;
  const hx = x2 - h * Math.cos(a), hy = y2 - h * Math.sin(a);
  let g = `<line x1="${x1}" y1="${y1}" x2="${hx}" y2="${hy}" stroke="${color}" stroke-width="2.5"${dashed ? ' stroke-dasharray="9 7"' : ''}/>`;
  g += `<path d="M${x2} ${y2} L${x2 - h * Math.cos(a - 0.42)} ${y2 - h * Math.sin(a - 0.42)} L${x2 - h * Math.cos(a + 0.42)} ${y2 - h * Math.sin(a + 0.42)} Z" fill="${color}"/>`;
  if (label) g += text((x1 + x2) / 2, (y1 + y2) / 2 + labelDy, label, { anchor: 'middle', size: 18, fill: COLORS.cinza });
  return g;
}

export async function renderPng(svg, file, { width = 1600, height }) {
  const puppeteer = (await import('puppeteer-core')).default;
  const exe = [
    process.env.CHROME_PATH,
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'
  ].find(p => p && fs.existsSync(p));
  if (!exe) throw new Error('Chrome/Edge não encontrado; defina CHROME_PATH.');
  const browser = await puppeteer.launch({ executablePath: exe, headless: true, args: ['--no-sandbox'] });
  try {
    const page = await browser.newPage();
    await page.setViewport({ width, height, deviceScaleFactor: 1 });
    await page.setContent(`<!doctype html><html><body style="margin:0;background:#fff">${svg}</body></html>`);
    fs.mkdirSync(path.dirname(file), { recursive: true });
    await page.screenshot({ path: file, clip: { x: 0, y: 0, width, height } });
  } finally { await browser.close(); }
}
