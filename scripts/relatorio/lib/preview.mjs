// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Pré-visualização em PDF (Chrome headless) a partir do mesmo modelo do Word.
// ATENÇÃO: é uma aproximação (paginação do Chrome, sem numeração romana nem campos do Word); a referência é o .docx.
import fs from 'node:fs';
import path from 'node:path';
import { marked } from 'marked';

const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

export async function buildPreviewPdf(model, reportDir, outPdf) {
  const toc = [], figList = [], tabList = [];
  const render = (tokens, { annex = false } = {}) => {
    const out = [];
    for (const t of tokens) {
      if (t.type === 'heading') {
        const num = '';
        const title = t.text;
        if (t.depth <= 2) toc.push({ d: t.depth, text: `${num}${title}` });
        out.push({ type: 'html', raw: '', text: `<h${Math.min(t.depth, 3)}>${num ? `<span class="n">${num}</span>` : ''}${marked.parseInline(title)}</h${Math.min(t.depth, 3)}>\n` });
        continue;
      }
      if (t._fig) {
        const f = t._fig; const p = path.resolve(reportDir, f.href);
        figList.push(`Figura ${f.label}. ${f.alt}`);
        const src = fs.existsSync(p) ? `data:image/png;base64,${fs.readFileSync(p).toString('base64')}` : '';
        out.push({ type: 'html', raw: '', text: `<figure>${src ? `<img src="${src}">` : '<p class="miss">[FIGURA EM FALTA]</p>'}<figcaption><b>Figura ${f.label}.</b> ${marked.parseInline(f.alt)}</figcaption></figure>\n` });
        continue;
      }
      if (t.type === 'table' && t._cap) {
        tabList.push(`Quadro ${t._cap.label}. ${t._cap.title}`);
        out.push({ type: 'html', raw: '', text: `<p class="cap"><b>Quadro ${t._cap.label}.</b> ${marked.parseInline(t._cap.title)}</p>\n` });
      }
      if (t._note) { out.push({ type: 'html', raw: '', text: `<p class="nota">${marked.parser([{ type: 'paragraph', raw: t.raw, text: t.text, tokens: t.tokens }]).replace(/^<p>|<\/p>\s*$/g, '')}</p>\n` }); continue; }
      out.push(t);
    }
    out.links = {};
    return marked.parser(out);
  };
  const body = model.chapters.map(c => render(c.tokens)).join('\n');
  const annex = render(model.annex, { annex: true });
  const refs = model.references.map(r => `<p class="ref">${marked.parseInline(r)}</p>`).join('\n');
  const c = model.cover;
  const mk = (s) => s.replace(/\[(?:A PREENCHER|GRÁFICO A GERAR|FIGURA EM FALTA)[^\]]*\]/g, (m) => `<mark>${m}</mark>`);
  const front = [model.front.resumo, model.front.agrad].map(toks => marked.parser(toks.map(t => t.type === 'heading' ? { ...t, text: t.text } : t))).join('\n');
  const html = `<!doctype html><html lang="pt-PT"><head><meta charset="utf-8"><style>
@page{size:A4;margin:25mm}
body{font-family:'Times New Roman',Times,serif;font-size:12pt;line-height:1.5;margin:0;text-align:justify;hyphens:auto}
p{margin:0;text-indent:1.25cm} h1{font-size:15pt;page-break-before:always;margin:0 0 18pt} h2{font-size:13pt;margin:18pt 0 8pt;page-break-after:avoid} h3{font-size:12pt;font-style:italic;margin:12pt 0 6pt;page-break-after:avoid}
.n{display:inline-block;min-width:1.2cm} .cover{text-align:center;page-break-after:always} .cover p{text-indent:0;margin:6pt 0}
.t1{font-size:32pt;font-weight:bold;margin-top:60pt} .sub{font-style:italic;font-size:15pt;margin-bottom:50pt}
table{border-collapse:collapse;width:100%;font-size:10pt;line-height:1.25;margin:4pt 0 10pt;page-break-inside:auto} th,td{border:1px solid #999;padding:3pt 4pt;text-align:left;vertical-align:top} th{background:#e7edf3} tr{page-break-inside:avoid}
figure{margin:12pt 0;text-align:center;page-break-inside:avoid} figure img{max-width:100%;max-height:560px} figcaption{font-size:11pt;line-height:1.3;margin-top:4pt}
.cap{font-size:11pt;text-indent:0;margin-top:12pt;page-break-after:avoid;line-height:1.3} .nota{font-size:10pt;text-indent:0;line-height:1.3;margin-bottom:10pt}
li{margin-bottom:2pt;text-align:justify} ul,ol{margin:4pt 0} code{font-family:'Courier New',monospace;font-size:10.5pt} pre{background:#f2f2f2;padding:4pt;font-size:9.5pt;line-height:1.2;white-space:pre-wrap}
.ref{padding-left:1.25cm;text-indent:-1.25cm;text-align:left;margin-bottom:6pt} mark{background:#ffff00} .toc{text-indent:0;line-height:1.35;text-align:left} .toc.d1{font-weight:bold;margin-top:6pt} .toc.d2{padding-left:0.8cm}
.tt{text-align:center;font-size:15pt;font-weight:bold;page-break-before:always;margin-bottom:18pt;text-indent:0}
blockquote{margin:6pt 1.2cm;font-style:italic}
</style></head><body>${mk(`
<div class="cover"><p><b>${esc(c.instituicao ?? '')}</b></p><p>${esc(c.faculdade ?? '')}</p><p>${esc(c.curso ?? '')}</p>
<p class="t1">${esc(c.titulo ?? '')}</p><p class="sub">${esc(c.subtitulo ?? '')}</p><p>${esc(c.tipo ?? '')}</p><p style="margin-top:60pt"><b>Autor</b><br>${esc(c.autor ?? '')}</p>
<p><b>Orientador</b><br>${esc(c.orientador ?? '')}</p><p style="margin-top:50pt">${esc(c.local ?? '')}<br>${esc(c.data ?? '')}</p></div>
${front}
<p class="tt">Índice</p>${toc.map(e => `<p class="toc d${e.d}">${esc(e.text)}</p>`).join('')}
<p class="tt">Lista de figuras</p>${figList.map(e => `<p class="toc">${esc(e)}</p>`).join('')}
<p class="tt">Lista de quadros</p>${tabList.map(e => `<p class="toc">${esc(e)}</p>`).join('')}
${body}<h1>Referências</h1>${refs}${annex}`)}</body></html>`;
  // O índice acima foi preenchido durante a renderização (toc/figList/tabList são arrays preenchidos antes de montar o HTML).
  if (process.env.PREVIEW_HTML) fs.writeFileSync(process.env.PREVIEW_HTML, html);
  const puppeteer = (await import('puppeteer-core')).default;
  const exe = [process.env.CHROME_PATH, 'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(p => p && fs.existsSync(p));
  if (!exe) throw new Error('Chrome/Edge não encontrado; defina CHROME_PATH.');
  const browser = await puppeteer.launch({ executablePath: exe, headless: true, args: ['--no-sandbox'] });
  try {
    const page = await browser.newPage();
    await page.setContent(html, { waitUntil: 'load' });
    await page.pdf({ path: outPdf, format: 'A4', margin: { top: '25mm', bottom: '25mm', left: '25mm', right: '25mm' }, printBackground: true, displayHeaderFooter: true,
      headerTemplate: '<span></span>', footerTemplate: '<div style="font-size:10px;width:100%;text-align:center;font-family:Times New Roman"><span class="pageNumber"></span></div>' });
  } finally { await browser.close(); }
  const pdf = fs.readFileSync(outPdf, 'latin1');
  const pages = (pdf.match(/\/Type\s*\/Page[^s]/g) ?? []).length;
  fs.writeFileSync(path.join(reportDir, 'build-relatorio.previa.json'), JSON.stringify({ paginasPDF: pages }, null, 2));
  return `${outPdf} (${pages} páginas)`;
}
