#!/usr/bin/env node
// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Construtor do relatório final em Word (.docx) e da pré-visualização em PDF.
// Uso: node build-docx.mjs [--sem-pdf] [--out <ficheiro.docx>]
// Lê docs/academic/relatorio/capitulos/*.md por ordem (00-capa, 00-resumo…, 01…12, 07a entre 07 e 08, 13-anexos),
// referencias*.md, e, se existirem, os resultados reais de dados/saida/ (importador de feedback).
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import JSZip from 'jszip';
import { marked } from 'marked';
import {
  Document, Packer, Paragraph, TextRun, ImageRun, Table, TableRow, TableCell, WidthType, ShadingType, AlignmentType, HeadingLevel,
  LevelFormat, TableOfContents, StyleLevel, PageNumber, NumberFormat, Header, Footer, BorderStyle, ExternalHyperlink, SectionType,
  TabStopType, VerticalAlign, LineRuleType
} from 'docx';
import { loadModel, warnings } from './lib/model.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '../..');
const reportDir = process.env.RELATORIO_DIR ? path.resolve(process.env.RELATORIO_DIR) : path.join(repo, 'docs/academic/relatorio');
const args = process.argv.slice(2);
const outFile = path.resolve(args.includes('--out') ? args[args.indexOf('--out') + 1] : path.join(reportDir, 'PocketVault-Relatorio-Final.docx'));
const FONT = 'Times New Roman';
const CM = 567; // 1 cm em DXA
const PAGE_W = 11906, PAGE_H = 16838, MARGIN = Math.round(2.5 * CM); // A4, margens de 2,5 cm
const TEXT_W = PAGE_W - 2 * MARGIN; // 9070 DXA ≈ 16 cm
const MAX_IMG_PX = 600;

import { createHash } from 'node:crypto';
const require_hash = (d) => createHash('sha1').update(d).digest('hex');
const model = loadModel(reportDir);

// ---------------- inline ----------------
function runsFromTokens(tokens, st = {}, state = { hl: false }) {
  const out = [];
  for (const t of tokens ?? []) {
    switch (t.type) {
      case 'text': case 'escape': {
        if (t.tokens && t.type === 'text' && t.tokens.length) { out.push(...runsFromTokens(t.tokens, st, state)); break; }
        out.push(...textRuns(t.text ?? t.raw, st, state)); break;
      }
      case 'strong': out.push(...runsFromTokens(t.tokens, { ...st, bold: true }, state)); break;
      case 'em': out.push(...runsFromTokens(t.tokens, { ...st, italics: true }, state)); break;
      case 'del': out.push(...runsFromTokens(t.tokens, { ...st, strike: true }, state)); break;
      case 'codespan': out.push(new TextRun({ text: unesc(t.text), font: 'Courier New', size: st.size ? st.size - 2 : 21, bold: st.bold, italics: st.italics, shading: state.hl ? { type: ShadingType.CLEAR, fill: 'FFFF00', color: 'auto' } : undefined })); break;
      case 'br': out.push(new TextRun({ break: 1 })); break;
      case 'link': {
        const kids = runsFromTokens(t.tokens, { ...st, link: true }, state);
        out.push(new ExternalHyperlink({ link: t.href, children: kids.length ? kids : [new TextRun({ text: t.href, style: 'Hyperlink' })] })); break;
      }
      case 'image': break; // imagens tratadas ao nível do bloco
      case 'html': if (!/^<!--/.test(t.text.trim())) out.push(...textRuns(t.text.replace(/<[^>]+>/g, ''), st, state)); break;
      default: if (t.raw) out.push(...textRuns(t.raw, st, state));
    }
  }
  return out;
}
const unesc = (s) => s.replace(/&amp;/g, '&').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#39;/g, "'");

function textRuns(raw, st, state) {
  const s = unesc(raw);
  const runs = [];
  // marcadores a destacar a amarelo, também quando atravessam tokens (estado em `state.hl`)
  let i = 0;
  while (i < s.length) {
    if (!state.hl) {
      const mm = /\[(A PREENCHER|GRÁFICO A GERAR|FIGURA EM FALTA)/.exec(s.slice(i)); const j = mm ? i + mm.index : -1;
      if (j < 0) { runs.push(mk(s.slice(i), st, false)); break; }
      if (j > i) runs.push(mk(s.slice(i, j), st, false));
      state.hl = true; i = j; continue;
    }
    const k = s.indexOf(']', i);
    if (k < 0) { runs.push(mk(s.slice(i), st, true)); break; }
    runs.push(mk(s.slice(i, k + 1), st, true)); state.hl = false; i = k + 1;
  }
  return runs.filter(r => r);
}
const mk = (text, st, hl) => text ? new TextRun({
  text, bold: st.bold, italics: st.italics, strike: st.strike, size: st.size, color: st.color,
  style: st.link ? 'Hyperlink' : undefined, shading: hl ? { type: ShadingType.CLEAR, fill: 'FFFF00', color: 'auto' } : undefined
}) : null;

const inline = (tokens, st = {}) => runsFromTokens(tokens, st, { hl: false });

// ---------------- blocos ----------------
const numbering = [
  { reference: 'headings', levels: [
    { level: 0, format: LevelFormat.DECIMAL, text: '%1', alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 567, hanging: 567 } } } },
    { level: 1, format: LevelFormat.DECIMAL, text: '%1.%2', alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 709, hanging: 709 } } } },
    { level: 2, format: LevelFormat.DECIMAL, text: '%1.%2.%3', alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 851, hanging: 851 } } } }
  ] },
  { reference: 'bullets', levels: [0, 1, 2, 3].map(l => ({ level: l, format: LevelFormat.BULLET, text: l % 2 ? '–' : '•', alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 720 + 360 * l, hanging: 360 } } } })) }
];
let olCount = 0;
const newOrdered = () => {
  const ref = `ol-${++olCount}`;
  numbering.push({ reference: ref, levels: [0, 1, 2].map(l => ({ level: l, format: LevelFormat.DECIMAL, text: `%${l + 1}.`, alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 720 + 360 * l, hanging: 360 } } } })) });
  return ref;
};

let mediaCount = 0; const missingImages = []; const uniqueImages = new Set();
function imageParagraphs(t) {
  const f = t._fig; const p = path.resolve(reportDir, f.href);
  const cap = new Paragraph({ style: 'LegendaFigura', children: [new TextRun({ text: `Figura ${f.label}. `, bold: true }), ...inline(marked.lexer(f.alt)[0]?.tokens ?? [{ type: 'text', text: f.alt }])] });
  if (!fs.existsSync(p)) { missingImages.push(f.href); return [new Paragraph({ style: 'Corpo', children: [new TextRun({ text: `[FIGURA EM FALTA: ${f.href}]`, shading: { type: ShadingType.CLEAR, fill: 'FFFF00', color: 'auto' }, bold: true })] }), cap]; }
  const data = fs.readFileSync(p);
  if (data.readUInt32BE(0) !== 0x89504e47) throw new Error(`Não é PNG: ${p}`);
  const w0 = data.readUInt32BE(16), h0 = data.readUInt32BE(20);
  let w = Math.min(MAX_IMG_PX, w0), h = Math.round(h0 * (w / w0)); if (h > 760) { w = Math.round(w * 760 / h); h = 760; }
  mediaCount++; uniqueImages.add(require_hash(data));
  return [
    new Paragraph({ style: 'Figura', keepNext: true, children: [new ImageRun({ type: 'png', data, transformation: { width: w, height: h }, altText: { title: `Figura ${f.label}`, description: f.alt.slice(0, 250), name: path.basename(p) } })] }),
    cap
  ];
}

function tableBlock(t) {
  const cols = t.header.length;
  const lens = t.header.map((h, c) => Math.max(h.text.length, ...t.rows.map(r => (r[c]?.text ?? '').length)) );
  const weights = lens.map(l => Math.min(Math.max(l, 8), 60) ** 0.75);
  const sum = weights.reduce((a, b) => a + b, 0);
  let widths = weights.map(w => Math.max(Math.round((w / sum) * TEXT_W), 850));
  const over = widths.reduce((a, b) => a + b, 0) - TEXT_W; if (over) widths[widths.indexOf(Math.max(...widths))] -= over;
  const bd = { style: BorderStyle.SINGLE, size: 4, color: 'A6A6A6' };
  const borders = { top: bd, bottom: bd, left: bd, right: bd };
  const al = (a) => a === 'right' ? AlignmentType.RIGHT : a === 'center' ? AlignmentType.CENTER : AlignmentType.LEFT;
  const cell = (c, i, header) => new TableCell({
    width: { size: widths[i], type: WidthType.DXA }, borders, verticalAlign: VerticalAlign.TOP,
    shading: header ? { fill: 'E7EDF3', type: ShadingType.CLEAR, color: 'auto' } : undefined,
    margins: { top: 50, bottom: 50, left: 90, right: 90 },
    children: [new Paragraph({ style: 'TabelaTexto', alignment: al(t.align[i]), keepNext: false, children: inline(c.tokens, header ? { bold: true } : {}) })]
  });
  const rows = [new TableRow({ tableHeader: true, cantSplit: true, children: t.header.map((c, i) => cell(c, i, true)) }),
    ...t.rows.map(r => new TableRow({ cantSplit: true, children: r.map((c, i) => cell(c, i, false)) }))];
  const out = [];
  if (t._cap) out.push(new Paragraph({ style: 'LegendaQuadro', keepNext: true, children: [new TextRun({ text: `Quadro ${t._cap.label}. `, bold: true }), ...inline(marked.lexer(t._cap.title)[0]?.tokens ?? [{ type: 'text', text: t._cap.title }])] }));
  out.push(new Table({ width: { size: TEXT_W, type: WidthType.DXA }, columnWidths: widths, rows }));
  out.push(new Paragraph({ style: 'Nota', children: [] }));
  return out;
}

function listBlock(t, level = 0, ref = null) {
  const out = []; ref = ref ?? (t.ordered ? newOrdered() : 'bullets');
  for (const it of t.items) {
    const kids = [];
    const nested = [];
    for (const c of it.tokens) { if (c.type === 'list') nested.push(c); else kids.push(c); }
    const toks = kids.flatMap(k => k.type === 'text' ? (k.tokens ?? [k]) : k.type === 'paragraph' ? k.tokens : []);
    out.push(new Paragraph({ style: 'Lista', numbering: { reference: ref, level: Math.min(level, t.ordered ? 2 : 3) }, children: inline(toks) }));
    for (const n of nested) out.push(...listBlock(n, level + 1, n.ordered ? newOrdered() : 'bullets'));
  }
  return out;
}

function blocks(tokens, { annex = false } = {}) {
  const out = [];
  for (const t of tokens) {
    switch (t.type) {
      case 'heading': {
        const lvl = Math.min(t.depth, 3);
        const heading = [HeadingLevel.HEADING_1, HeadingLevel.HEADING_2, HeadingLevel.HEADING_3][lvl - 1];
        out.push(new Paragraph({ heading, children: inline(t.tokens) }));
        break;
      }
      case 'paragraph':
        if (t._fig) out.push(...imageParagraphs(t));
        else out.push(new Paragraph({ style: t._note ? 'Nota' : 'Corpo', children: inline(t.tokens) }));
        break;
      case 'list': out.push(...listBlock(t)); break;
      case 'table': out.push(...tableBlock(t)); break;
      case 'code':
        for (const line of t.text.split(/\r?\n/)) out.push(new Paragraph({ style: 'Codigo', children: [new TextRun({ text: line === '' ? ' ' : line, font: 'Courier New', size: 19 })] }));
        out.push(new Paragraph({ style: 'Nota', children: [] }));
        break;
      case 'blockquote': for (const c of t.tokens) if (c.type === 'paragraph') out.push(new Paragraph({ style: 'Citacao', children: inline(c.tokens, { italics: true }) })); break;
      case 'hr': case 'html': case 'space': break;
      default: if (t.raw?.trim()) out.push(new Paragraph({ style: 'Corpo', children: [new TextRun(t.raw.trim())] }));
    }
  }
  return out;
}

// ---------------- pré-textuais ----------------
const cv = model.cover; const hlRun = (t, o = {}) => new TextRun({ text: t ?? '', font: FONT, shading: /\[A PREENCHER/.test(t ?? '') ? { type: ShadingType.CLEAR, fill: 'FFFF00', color: 'auto' } : undefined, ...o });
const centre = (t, o = {}, p = {}) => new Paragraph({ alignment: AlignmentType.CENTER, spacing: { before: p.before ?? 0, after: p.after ?? 120, line: 276 }, children: [hlRun(t, o)] });
function coverPage(rosto = false) {
  const c = [
    centre(cv.instituicao, { size: 28, bold: true }, { before: 0, after: 60 }),
    centre(cv.faculdade, { size: 26 }), centre(cv.curso, { size: 26 }, { after: 1500 }),
    centre(cv.titulo, { size: 64, bold: true }, { after: 240 }),
    centre(cv.subtitulo, { size: 30, italics: true }, { after: 900 }),
    centre(cv.tipo, { size: 28 }, { after: 1300 }),
    centre('Autor', { size: 22, bold: true }, { after: 0 }), centre(`${cv.autor}${cv.numero && !/PREENCHER/.test(cv.numero) ? ` (${cv.numero})` : ''}`, { size: 26 }, { after: 200 })
  ];
  if (rosto) {
    c.push(centre('Orientador', { size: 22, bold: true }, { after: 0 }), centre(cv.orientador, { size: 26 }, { after: 120 }));
    if (cv.coorientador && !/se existir/.test(cv.coorientador)) c.push(centre('Coorientador', { size: 22, bold: true }, { after: 0 }), centre(cv.coorientador, { size: 26 }, { after: 120 }));
  } else if (cv.orientador) c.push(centre('Orientador', { size: 22, bold: true }, { after: 0 }), centre(cv.orientador, { size: 26 }, { after: 120 }));
  c.push(centre(`${cv.local ?? ''}`, { size: 26 }, { before: 900, after: 0 }), centre(cv.data, { size: 26 }));
  if (rosto && cv.nota) c.push(centre(cv.nota, { size: 18, italics: true }, { before: 900 }));
  return c;
}
const preTitle = (t) => new Paragraph({ style: 'TituloPreTextual', children: [new TextRun(t)] });
function frontBlocks(tokens) {
  // Cada "# X" torna-se título pré-textual; o resto, parágrafos
  const out = []; let first = true;
  for (const t of tokens) {
    if (t.type === 'heading') { const p = preTitle(t.text); out.push(...(first ? [] : [new Paragraph({ children: [], pageBreakBefore: true })]), p); first = false; continue; }
    if (t.type === 'paragraph') {
      const plain = t.raw.trim();
      out.push(new Paragraph({ style: /^\*\*Palavras-chave|^\*\*Keywords/.test(plain) ? 'Corpo' : 'Corpo', indent: /^\*\*(Palavras|Keywords)/.test(plain) ? { firstLine: 0 } : undefined, children: inline(t.tokens) }));
    }
  }
  return out;
}

// ---------------- estilos ----------------
const para = (o) => ({ spacing: { line: 360, lineRule: LineRuleType.AUTO, before: 0, after: 0 }, ...o });
const styles = {
  default: { document: { run: { font: FONT, size: 24 }, paragraph: { spacing: { line: 360, before: 0, after: 0 } } } },
  characterStyles: [{ id: 'Hyperlink', name: 'Hyperlink', basedOn: 'DefaultParagraphFont', run: { color: '1F4E8C', underline: { type: 'single' } } }],
  paragraphStyles: [
    { id: 'Normal', name: 'Normal', run: { font: FONT, size: 24 }, paragraph: { spacing: { line: 360 } } },
    { id: 'Heading1', name: 'Heading 1', basedOn: 'Normal', next: 'Corpo', quickFormat: true, run: { font: FONT, size: 30, bold: true }, paragraph: para({ spacing: { before: 0, after: 360, line: 360 }, keepNext: true, keepLines: true, pageBreakBefore: true, outlineLevel: 0 }) },
    { id: 'Heading2', name: 'Heading 2', basedOn: 'Normal', next: 'Corpo', quickFormat: true, run: { font: FONT, size: 26, bold: true }, paragraph: para({ spacing: { before: 360, after: 160, line: 360 }, keepNext: true, keepLines: true, outlineLevel: 1 }) },
    { id: 'Heading3', name: 'Heading 3', basedOn: 'Normal', next: 'Corpo', quickFormat: true, run: { font: FONT, size: 24, bold: true, italics: true }, paragraph: para({ spacing: { before: 240, after: 120, line: 360 }, keepNext: true, keepLines: true, outlineLevel: 2 }) },
    { id: 'Corpo', name: 'Corpo de texto', basedOn: 'Normal', quickFormat: true, run: { font: FONT, size: 24 }, paragraph: { alignment: AlignmentType.JUSTIFIED, indent: { firstLine: 709 }, spacing: { line: 360, before: 0, after: 0 } } },
    { id: 'Lista', name: 'Item de lista', basedOn: 'Normal', run: { font: FONT, size: 24 }, paragraph: { alignment: AlignmentType.JUSTIFIED, spacing: { line: 360, before: 0, after: 40 } } },
    { id: 'TabelaTexto', name: 'Texto de tabela', basedOn: 'Normal', run: { font: FONT, size: 20 }, paragraph: { alignment: AlignmentType.LEFT, spacing: { line: 252, before: 0, after: 0 } } },
    { id: 'LegendaFigura', name: 'LegendaFigura', basedOn: 'Normal', next: 'Corpo', run: { font: FONT, size: 22 }, paragraph: { alignment: AlignmentType.CENTER, spacing: { line: 264, before: 80, after: 280 }, keepLines: true } },
    { id: 'LegendaQuadro', name: 'LegendaQuadro', basedOn: 'Normal', next: 'TabelaTexto', run: { font: FONT, size: 22 }, paragraph: { alignment: AlignmentType.LEFT, spacing: { line: 264, before: 240, after: 100 }, keepNext: true, keepLines: true } },
    { id: 'Figura', name: 'Figura', basedOn: 'Normal', paragraph: { alignment: AlignmentType.CENTER, spacing: { line: 240, before: 240, after: 0 }, keepNext: true } },
    { id: 'Nota', name: 'Nota de figura ou quadro', basedOn: 'Normal', run: { font: FONT, size: 20 }, paragraph: { alignment: AlignmentType.LEFT, spacing: { line: 252, before: 60, after: 200 } } },
    { id: 'Codigo', name: 'Bloco de código', basedOn: 'Normal', run: { font: 'Courier New', size: 19 }, paragraph: { alignment: AlignmentType.LEFT, shading: { type: ShadingType.CLEAR, fill: 'F2F2F2', color: 'auto' }, indent: { left: 284 }, spacing: { line: 240, before: 0, after: 0 }, keepLines: true } },
    { id: 'Citacao', name: 'Citação', basedOn: 'Normal', run: { font: FONT, size: 22, italics: true }, paragraph: { alignment: AlignmentType.JUSTIFIED, indent: { left: 720, right: 360 }, spacing: { line: 276, before: 80, after: 80 } } },
    { id: 'TituloPreTextual', name: 'Título pré-textual', basedOn: 'Normal', next: 'Corpo', run: { font: FONT, size: 30, bold: true }, paragraph: { alignment: AlignmentType.CENTER, spacing: { before: 0, after: 360, line: 360 }, keepNext: true } },
    { id: 'Referencia', name: 'Referência bibliográfica', basedOn: 'Normal', run: { font: FONT, size: 24 }, paragraph: { alignment: AlignmentType.LEFT, indent: { left: 720, hanging: 720 }, spacing: { line: 360, before: 0, after: 120 } } },
    { id: 'TOC1', name: 'toc 1', basedOn: 'Normal', next: 'Normal', run: { font: FONT, size: 24, bold: true }, paragraph: { spacing: { line: 300, before: 120, after: 40 }, tabStops: [{ type: TabStopType.RIGHT, position: TEXT_W, leader: 'dot' }] } },
    { id: 'TOC2', name: 'toc 2', basedOn: 'Normal', next: 'Normal', run: { font: FONT, size: 24 }, paragraph: { indent: { left: 284 }, spacing: { line: 300, before: 0, after: 20 }, tabStops: [{ type: TabStopType.RIGHT, position: TEXT_W, leader: 'dot' }] } },
    { id: 'TOC3', name: 'toc 3', basedOn: 'Normal', next: 'Normal', run: { font: FONT, size: 22 }, paragraph: { indent: { left: 568 }, spacing: { line: 276, before: 0, after: 0 }, tabStops: [{ type: TabStopType.RIGHT, position: TEXT_W, leader: 'dot' }] } },
    { id: 'TableofFigures', name: 'table of figures', basedOn: 'Normal', next: 'Normal', run: { font: FONT, size: 22 }, paragraph: { spacing: { line: 300, before: 0, after: 40 }, tabStops: [{ type: TabStopType.RIGHT, position: TEXT_W, leader: 'dot' }] } }
  ]
};

// ---------------- secções ----------------
const pageProps = (extra = {}) => ({ page: { size: { width: PAGE_W, height: PAGE_H }, margin: { top: MARGIN, bottom: MARGIN, left: MARGIN, right: MARGIN, header: 709, footer: 709 }, ...extra } });
const footer = () => new Footer({ children: [new Paragraph({ alignment: AlignmentType.CENTER, children: [new TextRun({ children: [PageNumber.CURRENT], font: FONT, size: 22 })] })] });
const header = (t) => new Header({ children: [new Paragraph({ alignment: AlignmentType.RIGHT, border: { bottom: { style: BorderStyle.SINGLE, size: 4, color: '808080', space: 4 } }, spacing: { line: 240 }, children: [new TextRun({ text: t, italics: true, size: 20, font: FONT, color: '404040' })] })] });
const empty = () => new Footer({ children: [new Paragraph({ children: [] })] });
const emptyH = () => new Header({ children: [new Paragraph({ children: [] })] });
const listTitle = (t) => new Paragraph({ style: 'TituloPreTextual', pageBreakBefore: true, children: [new TextRun(t)] });

const refParas = model.references.map(r => new Paragraph({ style: 'Referencia', children: inline(marked.lexer(r)[0]?.tokens ?? [{ type: 'text', text: r }]) }));
const headTitle = 'PocketVault — Relatório final de licenciatura';

const frontChildren = [
  ...coverPage(true),
  new Paragraph({ children: [], pageBreakBefore: true }),
  ...frontBlocks(model.front.resumo),
  new Paragraph({ children: [], pageBreakBefore: true }),
  ...frontBlocks(model.front.agrad),
  new Paragraph({ children: [], pageBreakBefore: true }),
  preTitle('Índice'),
  new TableOfContents('Índice', { hyperlink: true, headingStyleRange: '1-3' }),
  listTitle('Lista de figuras'),
  new TableOfContents('Lista de figuras', { hyperlink: true, stylesWithLevels: [new StyleLevel('LegendaFigura', 1)] }),
  listTitle('Lista de quadros'),
  new TableOfContents('Lista de quadros', { hyperlink: true, stylesWithLevels: [new StyleLevel('LegendaQuadro', 1)] })
];

const bodyChildren = [];
for (const ch of model.chapters) bodyChildren.push(...blocks(ch.tokens));
bodyChildren.push(new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new TextRun('Referências')] }), ...refParas);
bodyChildren.push(...blocks(model.annex, { annex: true }).map((p, i, a) => p));

const sections = [
  { properties: { ...pageProps(), titlePage: false }, children: coverPage(false) },
  { properties: { type: SectionType.NEXT_PAGE, ...pageProps({ pageNumbers: { start: 1, formatType: NumberFormat.LOWER_ROMAN } }), titlePage: true },
    headers: { default: header(headTitle), first: emptyH() }, footers: { default: footer(), first: empty() }, children: frontChildren.slice(coverPage(true).length) /* a folha de rosto vai à parte abaixo */ }
];
// Folha de rosto como primeira página da secção pré-textual
sections[1].children = [...coverPage(true), ...frontChildren.slice(coverPage(true).length)];
sections.push({ properties: { type: SectionType.NEXT_PAGE, ...pageProps({ pageNumbers: { start: 1, formatType: NumberFormat.DECIMAL } }) },
  headers: { default: header(headTitle) }, footers: { default: footer() }, children: bodyChildren });

const doc = new Document({
  creator: model.cover.autor ?? 'Autor', title: `${model.cover.titulo ?? 'PocketVault'} — ${model.cover.tipo ?? 'Relatório final'}`, description: 'Relatório final de licenciatura',
  styles, numbering: { config: numbering }, features: { updateFields: true }, sections
});

const rawBuf = await Packer.toBuffer(doc);
// Remove as entradas de pasta do ZIP (o Word recusa-as em alguns serviços de edição na nuvem)
const buf = await (async () => { const src = await JSZip.loadAsync(rawBuf); const dst = new JSZip(); for (const [n, f] of Object.entries(src.files)) if (!f.dir) dst.file(n, await f.async('nodebuffer'), { date: new Date(0), createFolders: false }); return dst.generateAsync({ type: 'nodebuffer', compression: 'DEFLATE', mimeType: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document' }); })();
fs.mkdirSync(path.dirname(outFile), { recursive: true });
fs.writeFileSync(outFile, buf);

// ---------------- validação ----------------
const zip = await JSZip.loadAsync(buf);
const names = Object.keys(zip.files);
const docXml = await zip.file('word/document.xml').async('string');
const stylesXml = await zip.file('word/styles.xml').async('string');
function wellFormed(xml, name) {
  const stack = []; const re = /<(\/?)([A-Za-z_][\w:.-]*)([^>]*?)(\/?)>/g; let m; xml = xml.replace(/<\?[\s\S]*?\?>/g, '').replace(/<!--[\s\S]*?-->/g, '');
  while ((m = re.exec(xml))) { if (m[4] === '/') continue; if (m[1]) { const top = stack.pop(); if (top !== m[2]) throw new Error(`${name}: etiqueta </${m[2]}> sem par (esperado </${top}>)`); } else stack.push(m[2]); }
  if (stack.length) throw new Error(`${name}: etiquetas por fechar (${stack.slice(-3).join(', ')})`);
}
for (const n of names.filter(n => /^word\/.*\.xml$/.test(n))) wellFormed(await zip.file(n).async('string'), n);
const media = names.filter(n => /^word\/media\/.+/.test(n));
const drawings = (docXml.match(/<w:drawing>/g) ?? []).length;
const count = (re) => (docXml.match(re) ?? []).length;
const tocFields = count(/TOC \\/g);
const sectPr = count(/<w:sectPr/g);
const text = docXml.replace(/<w:instrText[^>]*>[\s\S]*?<\/w:instrText>/g, '').replace(/<[^>]+>/g, ' ');
const words = (text.match(/\S+/g) ?? []).length;
const styleIds = ['Heading1', 'Heading2', 'Heading3', 'Corpo', 'LegendaFigura', 'LegendaQuadro', 'TabelaTexto', 'Referencia'].filter(id => stylesXml.includes(`w:styleId="${id}"`));
const placeholders = count(/PREENCHER/g);

const report = {
  docx: outFile, bytes: buf.length, capitulos: model.chapters.map(c => `${c.key}:${c.file}`),
  figurasNoTexto: Object.keys(model.figs).length, imagensIncorporadas: media.length, drawingsNoDocumento: drawings, imagensEmFalta: missingImages,
  camposTOC: tocFields, secoes: sectPr, estilos: styleIds, referencias: model.references.length, resultadosReaisInjetados: model.injected,
  palavras: words, paginasEstimadas: Math.round(words / 380), marcadoresAPreencher: placeholders, avisos: warnings
};
if (drawings !== mediaCount || media.length !== uniqueImages.size) throw new Error(`Imagens inconsistentes: media=${media.length}, drawings=${drawings}, esperadas=${mediaCount}`);
if (styleIds.length < 8) throw new Error('Estilos em falta: ' + JSON.stringify(styleIds));
if (tocFields < 3) throw new Error('Campos TOC em falta');
fs.writeFileSync(path.join(reportDir, 'build-relatorio.log.json'), JSON.stringify(report, null, 2));
console.log(JSON.stringify(report, null, 2));

if (!args.includes('--sem-pdf')) {
  const { buildPreviewPdf } = await import('./lib/preview.mjs');
  const pdf = await buildPreviewPdf(model, reportDir, path.join(reportDir, 'PocketVault-Relatorio-Final-previa.pdf'));
  console.log('PDF de pré-visualização:', pdf);
}
