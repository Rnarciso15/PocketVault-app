#!/usr/bin/env node
// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Importador de feedback e KPIs para o capítulo «Avaliação com utilizadores».
// Lê CSV reais em docs/academic/relatorio/dados/ (nunca versionados) e produz:
//   dados/saida/resultados.md   fragmento Markdown (tabelas + avisos) para colar/ser injetado no capítulo
//   dados/saida/citacoes.md     citações anonimizadas (REVER MANUALMENTE antes de usar)
//   figuras/aval-*.png          gráficos (estrelas, 2FA, linguagem, evolução, NPS, categorias, KPIs)
// Não envia nada para a rede, não lê o nome nem o e-mail dos participantes.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { COLORS as C, vbarChart, lineChart, renderPng } from './lib/charts.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '../..');

export const AVISOS = [
  'As submissões **não** equivalem a participantes únicos: a mesma pessoa pode ter enviado mais do que uma resposta.',
  'As amostras voluntárias **não** representam o mercado nem todos os utilizadores: há viés de seleção.',
  'As instalações do Desktop sem conta ou sem ativação **não** aparecem nos indicadores.',
  'A «escrita cifrada» **não** distingue o Desktop da Web: ambos escrevem os mesmos registos.',
  'O NPS só é apresentado com pelo menos 10 respostas válidas; com menos, a percentagem seria enganadora.',
  'Contagens pequenas podem permitir reidentificação; retirar nomes não garante anonimato.'
];

// ---------- CSV (RFC 4180) ----------
export function parseCsv(textIn) {
  const t = textIn.replace(/^﻿/, '');
  const rows = []; let row = [], cur = '', q = false;
  for (let i = 0; i < t.length; i++) {
    const ch = t[i];
    if (q) { if (ch === '"') { if (t[i + 1] === '"') { cur += '"'; i++; } else q = false; } else cur += ch; }
    else if (ch === '"') q = true;
    else if (ch === ',') { row.push(cur); cur = ''; }
    else if (ch === '\n' || ch === '\r') { if (ch === '\r' && t[i + 1] === '\n') i++; row.push(cur); cur = ''; if (row.length > 1 || row[0] !== '') rows.push(row); row = []; }
    else cur += ch;
  }
  if (cur !== '' || row.length) { row.push(cur); rows.push(row); }
  if (!rows.length) return [];
  const head = rows[0].map(h => h.trim());
  return rows.slice(1).map(r => Object.fromEntries(head.map((h, i) => [h, unquoteFormula(r[i] ?? '')])));
}
// O servidor prefixa «'» às células que começam por = + - @ (proteção contra fórmulas).
const unquoteFormula = (v) => /^'\s*[=+\-@]/.test(v) ? v.slice(1) : v;

const num = (v) => { if (v === undefined || v === null || String(v).trim() === '') return null; const n = Number(String(v).replace(',', '.')); return Number.isFinite(n) ? n : null; };
const pt = (n, d = 2) => n === null || n === undefined ? '—' : n.toLocaleString('pt-PT', { maximumFractionDigits: d });
const pct = (a, b) => b ? `${pt((100 * a) / b, 1)} %` : '—';

// ---------- redação de citações ----------
export function redact(s) {
  return String(s ?? '')
    .replace(/[\w.+-]+@[\w-]+(\.[\w-]+)+/g, '[e-mail removido]')
    .replace(/https?:\/\/\S+/gi, '[ligação removida]')
    .replace(/\+?\d[\d\s().-]{6,}\d/g, '[número removido]')
    .replace(/\s+/g, ' ').trim();
}

// ---------- análise do feedback ----------
const FIELDS_TEXT = [['insecure', 'O que te fez sentir inseguro?'], ['twoFactorWhy', 'Porquê (2FA)?'], ['languageWhy', 'O que mudavas na linguagem?'], ['comment', 'Melhorias e sugestões']];
const CHOICE = { yes: 'Sim', partly: 'Em parte', no: 'Não' };
const CAT = { problem: 'Problema', suggestion: 'Sugestão', experience: 'Experiência' };

export function analyseFeedback(rows) {
  const fb = rows.filter(r => (r.kind ?? 'feedback') === 'feedback');
  const ignoredSupport = rows.length - fb.length;
  const rating = [0, 0, 0, 0, 0]; const ratings = [];
  for (const r of fb) { const n = num(r.rating); if (n && n >= 1 && n <= 5 && Number.isInteger(n)) { rating[n - 1]++; ratings.push(n); } }
  const choice = (field) => { const o = { yes: 0, partly: 0, no: 0 }; for (const r of fb) if (o[r[field]] !== undefined) o[r[field]]++; return o; };
  const twoFactor = choice('twoFactor'), language = choice('language');
  const cats = {}; for (const r of fb) if (r.category) cats[r.category] = (cats[r.category] ?? 0) + 1;
  const weeks = {};
  for (const r of fb) { const t = Date.parse(r.createdUtc); if (!Number.isNaN(t)) { const d = new Date(t); const dow = (d.getUTCDay() + 6) % 7; const mon = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate() - dow)); const k = mon.toISOString().slice(0, 10); weeks[k] = (weeks[k] ?? 0) + 1; } }
  const rec = fb.map(r => num(r.recommendation)).filter(v => v !== null && v >= 0 && v <= 10);
  let nps = { n: rec.length, value: null };
  if (rec.length >= 10) nps.value = Math.round(100 * (rec.filter(v => v >= 9).length - rec.filter(v => v <= 6).length) / rec.length);
  const sorted = [...ratings].sort((a, b) => a - b);
  const median = sorted.length ? (sorted.length % 2 ? sorted[(sorted.length - 1) / 2] : (sorted[sorted.length / 2 - 1] + sorted[sorted.length / 2]) / 2) : null;
  const quotes = [];
  for (const r of fb) for (const [f, label] of FIELDS_TEXT) { const v = redact(r[f]); if (v.length >= 3) quotes.push({ field: f, label, text: v.length > 300 ? v.slice(0, 297) + '…' : v }); }
  const hasNew = fb.some(r => 'twoFactor' in r || 'language' in r || 'insecure' in r);
  return { n: fb.length, ignoredSupport, rating, ratings: ratings.length, mean: ratings.length ? ratings.reduce((a, b) => a + b, 0) / ratings.length : null, median, twoFactor, language, cats, weeks, nps, quotes, hasNew };
}

// ---------- análise dos KPIs ----------
const KPI_LABEL = {
  'accounts/active': 'Contas ativas', 'accounts/verified': 'Contas verificadas', 'accounts/unverified': 'Contas por verificar', 'accounts/created-in-period': 'Contas criadas no período', 'accounts/ceiling': 'Teto de contas',
  'desktop/active-activations': 'Ativações Desktop em vigor', 'desktop/accounts-with-activation': 'Contas com Desktop ativado', 'desktop/activated-in-period': 'Ativações no período', 'desktop/active-sync-clients': 'Clientes de sincronização',
  'sync/vaults-with-encrypted-data': 'Cofres com dados cifrados', 'sync/vaults-written-in-period': 'Cofres com escrita no período', 'sync/records-changed-in-period': 'Registos alterados no período',
  'storage/used-bytes': 'Armazenamento usado (bytes)', 'storage/ceiling-bytes': 'Teto de armazenamento (bytes)', 'storage/used-percent': 'Armazenamento usado (%)',
  'feedback/submissions': 'Submissões de feedback', 'feedback/evaluations': 'Avaliações globais', 'feedback/average-rating': 'Classificação média', 'feedback/recommendation-responses': 'Respostas de recomendação', 'feedback/recommendation-index': 'Índice de recomendação (NPS)', 'feedback/support-open': 'Suporte por resolver'
};

export function analyseKpis(rowsByFile) {
  const snaps = new Map();
  for (const rows of rowsByFile) for (const r of rows) {
    if (!r.section || !r.generatedUtc) continue;
    const key = `${r.generatedUtc}|${r.periodDays}`;
    if (!snaps.has(key)) snaps.set(key, { generatedUtc: r.generatedUtc, days: r.periodDays, metrics: {}, categories: {}, notices: [] });
    const s = snaps.get(key);
    if (r.section === 'notice') s.notices.push(r.metric);
    else if (r.section === 'feedback-category') s.categories[r.metric] = num(r.value);
    else s.metrics[`${r.section}/${r.metric}`] = num(r.value);
  }
  const list = [...snaps.values()].sort((a, b) => Date.parse(a.generatedUtc) - Date.parse(b.generatedUtc));
  return { snapshots: list, latest: list.at(-1) ?? null };
}

// ---------- Markdown ----------
export function buildMarkdown(fb, kpi, { sintetico = false, geradoEm = new Date(), figs = new Set() } = {}) {
  const L = [];
  const fig = (name, legenda) => { if (figs.has(name)) L.push(`![${legenda}](figuras/aval-${name}.png)`, ''); };
  if (sintetico) L.push('> **ATENÇÃO — DADOS SINTÉTICOS.** Este fragmento foi gerado a partir de `exemplo-sintetico.csv` apenas para testar o procedimento. Não são resultados de utilizadores reais e **não** podem ser usados no relatório.', '');
  L.push(`<!-- gerado por scripts/relatorio/import-feedback.mjs em ${geradoEm.toISOString().slice(0, 10)} -->`, '');
  L.push('**Avisos de leitura obrigatórios.**', '');
  for (const a of AVISOS) L.push(`- ${a}`);
  L.push('');
  if (fb) {
    L.push('### Resultados do formulário de feedback', '');
    L.push(`Foram analisadas ${fb.n} submissões de feedback${fb.ignoredSupport ? ` (${fb.ignoredSupport} pedido(s) de suporte ignorado(s): contêm dados pessoais e não fazem parte desta análise)` : ''}. O número de submissões não é o número de participantes.`, '');
    L.push('**Quadro:** Classificação geral (1 a 5 estrelas)', '', '| Estrelas | Respostas | % das respostas válidas |', '|---|---:|---:|');
    fb.rating.forEach((c, i) => L.push(`| ${i + 1} | ${c} | ${pct(c, fb.ratings)} |`));
    L.push(`| Total válido | ${fb.ratings} | 100 % |`, '', `Média: ${pt(fb.mean)}; mediana: ${pt(fb.median, 1)} (n = ${fb.ratings}).`, '');
    fig('estrelas', `Distribuição da classificação geral (n = ${fb.ratings}). Amostra voluntária; fonte: exportação do formulário de feedback.`);
    if (fb.hasNew) {
      for (const [title, o] of [['O 2FA (Authenticator) faz sentido?', fb.twoFactor], ['A linguagem do site pareceu boa?', fb.language]]) {
        const tot = o.yes + o.partly + o.no;
        L.push(`**Quadro:** ${title}`, '', '| Resposta | Respostas | % |', '|---|---:|---:|');
        for (const k of ['yes', 'partly', 'no']) L.push(`| ${CHOICE[k]} | ${o[k]} | ${pct(o[k], tot)} |`);
        L.push(`| Total | ${tot} | 100 % |`, '');
        fig(title.startsWith('O 2FA') ? '2fa' : 'linguagem', `${title} (n = ${tot}). Amostra voluntária; fonte: exportação do formulário de feedback.`);
      }
    } else L.push('_O ficheiro de feedback não inclui as colunas das perguntas novas (`twoFactor`, `language`, `insecure`); ver `dados/LEIAME.md`._', '');
    if (Object.keys(fb.cats).length) { L.push('**Quadro:** Submissões por categoria', '', '| Categoria | Submissões |', '|---|---:|'); for (const [k, v] of Object.entries(fb.cats)) L.push(`| ${CAT[k] ?? k} | ${v} |`); L.push(''); fig('categorias', 'Submissões por categoria. Amostra voluntária; fonte: exportação do formulário de feedback.'); }
    fig('evolucao', 'Submissões por semana. As submissões não são participantes únicos.');
    L.push(fb.nps.value === null ? `NPS: **não calculado** (${fb.nps.n} respostas válidas; o mínimo é 10).` : `NPS: ${fb.nps.value} (n = ${fb.nps.n}).`, '');
    fig('nps', 'Distribuição da recomendação (detratores, passivos e promotores). Mínimo de 10 respostas válidas.');
  }
  if (kpi?.latest) {
    const s = kpi.latest;
    L.push('### Indicadores da plataforma (painel `/admin`)', '', `Instantâneo gerado em ${s.generatedUtc}, período de ${s.days} dias.`, '', '**Quadro:** Indicadores agregados', '', '| Indicador | Valor |', '|---|---:|');
    for (const [k, label] of Object.entries(KPI_LABEL)) if (s.metrics[k] !== undefined) L.push(`| ${label} | ${s.metrics[k] === null ? '—' : pt(s.metrics[k])} |`);
    L.push('');
    fig('kpis-evolucao', 'Indicadores da plataforma ao longo do tempo, a partir de exportações sucessivas do painel.');
    if (s.notices.length) { L.push('Avisos do painel:', ''); s.notices.forEach(n => L.push(`- ${n}`)); L.push(''); }
  }
  return L.join('\n') + '\n';
}

export function buildQuotes(fb, sintetico) {
  const L = ['# Citações anonimizadas (REVER MANUALMENTE)', '', sintetico ? '> **DADOS SINTÉTICOS.**' : '> Estas citações vêm de respostas reais. Antes de usar: confirmar que não identificam ninguém (contexto, profissão, local) e que o consentimento permite a citação. Nunca incluir nomes nem e-mails.', ''];
  for (const [, label] of FIELDS_TEXT) {
    const qs = fb.quotes.filter(q => q.label === label);
    if (!qs.length) continue;
    L.push(`## ${label}`, '');
    qs.forEach((q, i) => L.push(`${i + 1}. «${q.text}»`));
    L.push('');
  }
  return L.join('\n');
}

// ---------- execução ----------
async function main() {
  const args = process.argv.slice(2);
  const arg = (k, d) => { const i = args.indexOf(k); return i >= 0 ? args[i + 1] : d; };
  const sintetico = args.includes('--sintetico');
  const dir = path.resolve(arg('--dir', path.join(repo, 'docs/academic/relatorio/dados')));
  const outDir = path.resolve(arg('--out', path.join(dir, sintetico ? 'saida-sintetica' : 'saida')));
  const figDir = path.resolve(arg('--fig', sintetico ? path.join(outDir, 'figuras') : path.join(repo, 'docs/academic/relatorio/figuras')));
  const noPng = args.includes('--sem-png');
  const prefix = 'aval-';
  const files = fs.readdirSync(dir).filter(f => f.toLowerCase().endsWith('.csv')).filter(f => sintetico ? f.startsWith('exemplo-sintetico') : !f.startsWith('exemplo-sintetico'));
  if (!files.length) { console.error(`Sem CSV em ${dir}. Veja dados/LEIAME.md.`); process.exit(2); }
  const feedbackRows = [], kpiFiles = [];
  for (const f of files) {
    const rows = parseCsv(fs.readFileSync(path.join(dir, f), 'utf8'));
    const head = rows.length ? Object.keys(rows[0]) : [];
    if (head.includes('section') && head.includes('metric')) kpiFiles.push(rows);
    else if (head.includes('rating') || head.includes('createdUtc')) feedbackRows.push(...rows);
    else console.warn(`Ficheiro ignorado (cabeçalho desconhecido): ${f}`);
  }
  const fb = feedbackRows.length ? analyseFeedback(feedbackRows) : null;
  const kpi = kpiFiles.length ? analyseKpis(kpiFiles) : null;
  fs.mkdirSync(outDir, { recursive: true });
  if (fb) fs.writeFileSync(path.join(outDir, 'citacoes.md'), buildQuotes(fb, sintetico));
  const figs = new Set();
  const writeMd = () => { fs.writeFileSync(path.join(outDir, 'resultados.md'), buildMarkdown(fb, kpi, { sintetico, figs })); console.log(`Escrito ${path.join(outDir, 'resultados.md')}`); };
  if (noPng) { writeMd(); return; }
  const p = (n) => { figs.add(n); return path.join(figDir, `${prefix}${n}.png`); };
  const tag = sintetico ? ' (SINTÉTICO)' : '';
  if (fb && fb.ratings) await renderPng(vbarChart({ height: 700, title: `Classificação geral (n = ${fb.ratings})${tag}`, yLabel: 'N.º de respostas', items: fb.rating.map((v, i) => ({ label: `${i + 1} ★`, value: v, color: C.azul })), yMax: Math.max(5, Math.ceil(Math.max(...fb.rating) * 1.2)) }), p('estrelas'), { height: 700 });
  if (fb?.hasNew) {
    for (const [name, title, o] of [['2fa', 'O 2FA faz sentido?', fb.twoFactor], ['linguagem', 'A linguagem pareceu boa?', fb.language]]) {
      const tot = o.yes + o.partly + o.no; if (!tot) continue;
      await renderPng(vbarChart({ height: 700, title: `${title} (n = ${tot})${tag}`, yLabel: 'N.º de respostas', items: [{ label: 'Sim', value: o.yes, color: C.verde }, { label: 'Em parte', value: o.partly, color: C.laranja }, { label: 'Não', value: o.no, color: C.azul }], yMax: Math.max(5, Math.ceil(Math.max(o.yes, o.partly, o.no) * 1.2)) }), p(name), { height: 700 });
    }
  }
  if (fb && Object.keys(fb.weeks).length > 1) {
    const pts = Object.entries(fb.weeks).sort().map(([date, value]) => ({ date, value }));
    await renderPng(lineChart({ height: 700, title: `Submissões por semana (início na segunda-feira)${tag}`, yLabel: 'Submissões', series: [{ label: 'Submissões', color: C.azul, shape: 'circle', points: pts }] }), p('evolucao'), { height: 700 });
  }
  if (fb && Object.keys(fb.cats).length) await renderPng(vbarChart({ height: 700, title: `Submissões por categoria${tag}`, yLabel: 'Submissões', items: Object.entries(fb.cats).map(([k, v]) => ({ label: CAT[k] ?? k, value: v, color: C.azul })) }), p('categorias'), { height: 700 });
  if (fb?.nps.value !== null && fb) {
    const rec = feedbackRows.map(r => num(r.recommendation)).filter(v => v !== null && v >= 0 && v <= 10);
    const d = rec.filter(v => v <= 6).length, ps = rec.filter(v => v >= 7 && v <= 8).length, pr = rec.filter(v => v >= 9).length;
    await renderPng(vbarChart({ height: 700, title: `Recomendação: detratores, passivos e promotores (n = ${rec.length}, NPS ${fb.nps.value})${tag}`, yLabel: 'Respostas', items: [{ label: 'Detratores (0–6)', value: d, color: C.laranja }, { label: 'Passivos (7–8)', value: ps, color: C.cinza }, { label: 'Promotores (9–10)', value: pr, color: C.verde }] }), p('nps'), { height: 700 });
  }
  if (kpi && kpi.snapshots.length > 1) {
    const same = kpi.snapshots.filter(s => s.days === kpi.latest.days);
    if (same.length > 1) {
      const mk = (k, label, color, shape) => ({ label, color, shape, points: same.filter(s => s.metrics[k] != null).map(s => ({ date: s.generatedUtc.slice(0, 10), value: s.metrics[k] })) });
      await renderPng(lineChart({ height: 700, title: `Indicadores da plataforma ao longo do tempo${tag}`, yLabel: 'Contagem', series: [mk('accounts/active', 'Contas ativas', C.azul, 'circle'), mk('accounts/verified', 'Verificadas', C.laranja, 'square'), mk('desktop/active-activations', 'Ativações Desktop', C.verde, 'triangle')].filter(s => s.points.length) }), p('kpis-evolucao'), { height: 700 });
    }
  }
  writeMd();
  console.log(`Figuras em ${figDir}`);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await main();
