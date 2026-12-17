// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Modelo do relatório: lê os .md por ordem, resolve remissões, figuras, quadros e bibliografia.
// Partilhado pelo gerador de Word e pela pré-visualização em PDF.
// Numeração: os capítulos mantêm o número do ficheiro (07a → «7A»); os cabeçalhos trazem a numeração escrita pelo autor
// do capítulo. Figuras e quadros usam o número escrito na legenda («Figura 8.1 — …», «Quadro 6.1 — …») ou, se não existir,
// um número automático «<capítulo>.<ordem>».
import fs from 'node:fs';
import path from 'node:path';
import { marked } from 'marked';

export const warnings = [];
const warn = (m) => warnings.push(m);

const normKey = (k) => String(k).replace(/^0+(?=\d)/, '').toLowerCase();
const label = (n, s) => `${n}${s.toUpperCase()}`;
const readIfExists = (p) => { try { return fs.readFileSync(p, 'utf8'); } catch { return null; } };
const FIG_PREFIX = /^Figura\s+([0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)\s*[—–:.-]+\s*/;
const TAB_PREFIX = /^\**Quadro\s*([0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)?\s*[:.—–-]+\**\s*/;

export function loadModel(reportDir) {
  const capDir = path.join(reportDir, 'capitulos');
  const all = fs.readdirSync(capDir).filter(f => f.endsWith('.md')).sort().map(f => { const m = f.match(/^(\d+)([a-z]?)-(.*)\.md$/); return m ? { f, n: +m[1], s: m[2], slug: m[3] } : null; }).filter(Boolean);
  const find = (slug) => all.find(x => x.slug.startsWith(slug));
  const capa = find('capa'), resumo = find('resumo'), agrad = find('agradecimentos'), anexos = all.find(x => x.slug.startsWith('anexos'));
  const body = all.filter(x => x.n >= 1 && x !== anexos).sort((a, b) => a.n - b.n || a.s.localeCompare(b.s));
  const seen = new Set(); for (const x of body) { const k = label(x.n, x.s); if (seen.has(k)) warn(`Capítulo duplicado: ${k} (${x.f})`); seen.add(k); }

  const cover = {};
  if (capa) for (const l of fs.readFileSync(path.join(capDir, capa.f), 'utf8').split(/\r?\n/)) { const m = l.match(/^([a-z]+):\s*(.*)$/); if (m) cover[m[1]] = m[2].trim(); }

  // gráficos mapeados: figuras/mapa-graficos.json  { "6.1": { "file": "x.png" } }
  const mapa = JSON.parse(readIfExists(path.join(reportDir, 'figuras', 'mapa-graficos.json')) ?? '{}');
  let injected = false;
  const readMd = (x) => {
    let s = fs.readFileSync(path.join(capDir, x.f), 'utf8');
    if (/^07a/.test(x.f)) {
      const real = readIfExists(path.join(reportDir, 'dados', 'saida', 'resultados.md'));
      if (real) { s = s.replace(/<!-- AUTO:INICIO -->[\s\S]*?<!-- AUTO:FIM -->/, () => real.replace(/<!--[\s\S]*?-->/g, '').trim()); injected = true; }
    }
    return s;
  };

  // passo 1: rótulos de capítulos, secções, figuras e quadros
  const refs = { cap: {}, sec: {}, fig: {} };
  const files1 = body.map(x => ({ x, md: readMd(x) }));
  for (const { x, md } of files1) {
    const ck = label(x.n, x.s); refs.cap[normKey(ck)] = ck;
    let figK = 0;
    for (const t of marked.lexer(md)) {
      if (t.type === 'heading') { const m = t.text.match(/^(\d+[a-zA-Z]?(?:\.\d+)*)\.?\s/); if (m) refs.sec[normKey(m[1])] = m[1].replace(/^(\d+)([a-z])/, (_, a, b) => a + b.toUpperCase()); }
      if (t.type === 'paragraph' && t.tokens?.length === 1 && t.tokens[0].type === 'image') {
        figK++; const alt = t.tokens[0].text; const m = alt.match(FIG_PREFIX);
        refs.fig[path.basename(t.tokens[0].href).replace(/\.png$/i, '')] = m ? m[1] : `${ck}.${figK}`;
      }
    }
  }
  // chaves de secção: aceitar «7a.1» e «7A.1»
  const subst = (md, file) => md
    .replace(/\{fig:([^}]+)\}/g, (_, k) => refs.fig[k] ? `Figura ${refs.fig[k]}` : (warn(`${file}: remissão a figura desconhecida «${k}»`), `[?fig:${k}]`))
    .replace(/\{cap:([^}]+)\}/g, (_, k) => refs.cap[normKey(k)] ?? (warn(`${file}: remissão a capítulo desconhecido «${k}»`), `[?cap:${k}]`))
    .replace(/\{sec:([^}]+)\}/g, (_, k) => refs.sec[normKey(k)] ?? (warn(`${file}: remissão a secção desconhecida «${k}»`), `[?sec:${k}]`));

  const toFigure = (t, ck, k, im) => {
    const m = im.text.match(FIG_PREFIX);
    t._fig = { label: m ? m[1] : `${ck}.${k}`, alt: im.text.replace(FIG_PREFIX, ''), href: im.href, name: path.basename(im.href).replace(/\.png$/i, '') };
  };

  // passo 2: anotar tokens
  const annotate = (toks, ck, tabLetter = null) => {
    const out = []; let figK = 0, tabK = 0;
    for (let i = 0; i < toks.length; i++) {
      const t = toks[i];
      if (t.type === 'space') continue;
      if (t.type === 'heading') t._title = t.text;
      if (t.type === 'paragraph' && t.tokens?.length === 1 && t.tokens[0].type === 'image') { figK++; toFigure(t, ck, figK, t.tokens[0]); }
      else if (t.type === 'paragraph') {
        const raw = t.raw.trim();
        // marcador de gráfico por gerar, mapeado para um PNG real
        const gm = raw.match(/^\[GRÁFICO A GERAR:[\s\S]*«Figura\s+([0-9.]+)\s*[—–-]+\s*([^»]+)»/);
        if (gm && mapa[gm[1]] && fs.existsSync(path.join(reportDir, 'figuras', mapa[gm[1]].file))) {
          figK++; t._fig = { label: gm[1], alt: `${gm[2].trim()}. ${mapa[gm[1]].fonte ?? ''}`.trim(), href: `figuras/${mapa[gm[1]].file}`, name: mapa[gm[1]].file };
          out.push(t); continue;
        }
        const plain = raw.replace(/\*/g, '');
        const cm = plain.match(/^Quadro\s*([0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)?\s*[:.—–-]+\s*(.+)$/);
        const nxt = toks.slice(i + 1).find(z => z.type !== 'space');
        if (cm && nxt?.type === 'table') { tabK++; nxt._cap = { label: cm[1] && /\d/.test(cm[1]) ? cm[1] : (tabLetter ? `${tabLetter}${tabK}` : `${ck}.${tabK}`), title: cm[2].trim() }; continue; }
        if (/^\*?(Fonte|Nota)\b/.test(raw)) t._note = true;
        if (/^\[GRÁFICO A GERAR/.test(raw)) t._pending = true;
      }
      out.push(t);
    }
    return out;
  };

  const chapters = files1.map(({ x, md }) => ({ key: label(x.n, x.s), file: x.f, tokens: annotate(marked.lexer(subst(md, x.f)), label(x.n, x.s)) }));
  const simple = (x) => x ? marked.lexer(subst(fs.readFileSync(path.join(capDir, x.f), 'utf8'), x.f)).filter(t => t.type !== 'space') : [];
  const annex = anexos ? annotate(marked.lexer(subst(fs.readFileSync(path.join(capDir, anexos.f), 'utf8'), anexos.f)), 'A', 'A') : [];
  const front = { resumo: simple(resumo), agrad: simple(agrad) };

  // bibliografia: todos os referencias*.md (listas ou parágrafos com ano)
  const refFiles = fs.readdirSync(reportDir).filter(f => /^referencias.*\.md$/i.test(f)).sort((a, b) => (a === 'referencias.md' ? -1 : b === 'referencias.md' ? 1 : a.localeCompare(b)));
  const bib = new Map();
  const YEAR = /^[^()]{3,220}\((\d{4}[a-z]?(, [^)]*)?|s\.d\.)\)\./;
  for (const f of refFiles) {
    let skip = false;
    for (const line of fs.readFileSync(path.join(reportDir, f), 'utf8').split(/\r?\n/)) {
      if (/^#+\s/.test(line)) skip = /^#+\s*Notas/i.test(line);
      if (skip || /^\s*(#|>|<!--)/.test(line) || /Todas as entradas/.test(line)) continue;
      const m = line.match(/^\s*(?:[-*]|\d+\.)\s+(.*\S)\s*$/);
      const entry = m ? m[1] : (YEAR.test(line.trim()) ? line.trim() : null);
      if (!entry) continue;
      const plain = entry.replace(/[*_]/g, '').toLowerCase(); const ym = plain.match(/\((\d{4}[a-z]?|s\.d\.)/); const key = plain.replace(/[^a-z0-9à-ú]/g, '').slice(0, 12) + (ym?.[1] ?? '') + plain.slice((ym?.index ?? 0) + 8).replace(/[^a-z0-9à-ú]/g, '').slice(0, 14);
      if (!bib.has(key)) bib.set(key, entry);
    }
  }
  const references = [...bib.values()].sort((a, b) => a.replace(/[*_"«»]/g, '').localeCompare(b.replace(/[*_"«»]/g, ''), 'pt'));

  const pending = chapters.flatMap(c => c.tokens.filter(t => t._pending).map(() => c.file));
  if (pending.length) warn(`Gráficos por gerar sem PNG mapeado: ${pending.length} (${[...new Set(pending)].join(', ')})`);
  return { cover, front, chapters, annex, references, figs: refs.fig, injected, fileCount: all.length };
}
