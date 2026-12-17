// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera as páginas legais permanentes (PT-PT e EN), os documentos de docs/legal/, e mantém coerentes as
// modais e os rodapés existentes. Uso: node marketing/build/generate-legal.cjs   (sem rede, idempotente)
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const privacy = require('./legal-privacy.cjs');
const { terms, cookies } = require('./legal-terms-cookies.cjs');

const root = path.resolve(__dirname, '..');
const repo = path.resolve(root, '..');
const UPDATED = process.env.LEGAL_UPDATED || '2026-12-05';
const ORIGIN = 'https://pocketvault.pt';

const docs = {
  privacy: { content: privacy, pt: { url: '/privacidade/', dir: 'privacidade' }, en: { url: '/privacy/', dir: 'privacy' }, md: 'politica-de-privacidade', mdEn: 'privacy-policy' },
  terms: { content: terms, pt: { url: '/termos/', dir: 'termos' }, en: { url: '/terms/', dir: 'terms' }, md: 'termos-e-condicoes', mdEn: 'terms-and-conditions' },
  cookies: { content: cookies, pt: { url: '/cookies/', dir: 'cookies' }, en: { url: '/en/cookies/', dir: 'en/cookies' }, md: 'politica-de-cookies', mdEn: 'cookie-policy' }
};
const ui = {
  pt: { lang: 'pt-PT', skip: 'Saltar para o conteúdo', updated: 'Última atualização', toc: 'Neste documento', back: '← Voltar ao PocketVault', home: '/', switchLabel: 'EN',
    cookiesBtn: 'Preferências de cookies', nav: 'Informação legal', links: ['Política de privacidade', 'Termos e condições', 'Política de cookies', 'Suporte'], support: '/support/index.html',
    crumbs: [['/guide/index.html', 'Primeiros passos'], ['/trust/index.html', 'Confiança e segurança'], ['/feedback/index.html', 'Feedback'], ['/support/index.html', 'Suporte']],
    crumbLabel: 'Navegação de apoio', meta: 'PocketVault · Documento legal', note: 'Projeto académico gratuito e orientado para código aberto. Este texto não substitui aconselhamento jurídico.' },
  en: { lang: 'en', skip: 'Skip to content', updated: 'Last updated', toc: 'In this document', back: '← Back to PocketVault', home: '/en/', switchLabel: 'PT',
    cookiesBtn: 'Cookie preferences', nav: 'Legal information', links: ['Privacy policy', 'Terms and conditions', 'Cookie policy', 'Support'], support: '/en/support/index.html',
    crumbs: [['/en/guide/index.html', 'Getting started'], ['/en/trust/index.html', 'Trust and security'], ['/en/feedback/index.html', 'Feedback'], ['/en/support/index.html', 'Support']],
    crumbLabel: 'Supporting navigation', meta: 'PocketVault · Legal document', note: 'Free academic project oriented towards open source. This text is not legal advice.' }
};
const csp = "default-src 'none'; style-src 'self'; img-src 'self'; script-src 'self'; connect-src 'none'; font-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";
const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');
const abs = (p) => ORIGIN + p;

function legalFooter(lang) {
  const u = ui[lang];
  const urls = [docs.privacy[lang].url, docs.terms[lang].url, docs.cookies[lang].url, u.support];
  return `<footer class="public-footer wrap"><a href="${u.home}">${u.back}</a><nav class="public-footer-legal" aria-label="${u.nav}">${u.links.map((label, i) => `<a href="${urls[i]}">${label}</a>`).join('')}</nav><button class="consent-open" type="button" data-consent-open>${u.cookiesBtn}</button><p>© 2026 PocketVault</p></footer>`;
}

function page(key, lang) {
  const d = docs[key], c = d.content[lang], u = ui[lang], other = lang === 'pt' ? 'en' : 'pt';
  const self = d[lang].url, alt = d[other].url;
  const toc = `<nav class="legal-toc" aria-label="${u.toc}"><h2>${u.toc}</h2><ol>${c.sections.map((s) => `<li><a href="#${s.id}">${s.h}</a></li>`).join('')}</ol></nav>`;
  const body = c.sections.map((s, i) => `<section class="info-section legal-section" id="${s.id}"><h2><span class="legal-num">${i + 1}.</span> ${s.h}</h2>${s.html.trim()}</section>`).join('');
  const hreflangs = lang === 'pt'
    ? `<link rel="alternate" hreflang="pt-PT" href="${abs(self)}"><link rel="alternate" hreflang="en" href="${abs(alt)}">`
    : `<link rel="alternate" hreflang="pt-PT" href="${abs(alt)}"><link rel="alternate" hreflang="en" href="${abs(self)}">`;
  const crumbs = u.crumbs.map(([h, t]) => `<a href="${h}">${t}</a>`).join('');
  return `<!doctype html>
<html lang="${u.lang}" data-theme="dark"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="${csp}"><meta name="viewport" content="width=device-width, initial-scale=1"><meta name="description" content="${esc(c.lead)}"><meta name="theme-color" content="#282a2f"><meta name="color-scheme" content="dark"><title>${esc(c.title)} | PocketVault</title><link rel="canonical" href="${abs(self)}">${hreflangs}<link rel="icon" href="/assets/favicon.webp" type="image/webp"><link rel="stylesheet" href="/styles.css"><link rel="stylesheet" href="/public-pages.css"><script type="module" src="/public-pages.js"></script></head><body class="public-page"><a class="skip-link" href="#conteudo">${u.skip}</a><header class="public-header wrap"><a class="brand" href="${u.home}"><img src="/assets/favicon.webp" width="36" height="36" alt=""><span>Pocket<span class="brand-vault">Vault</span></span></a><div class="public-header-actions"><a href="${alt}" lang="${other === 'pt' ? 'pt-PT' : 'en'}" hreflang="${other === 'pt' ? 'pt-PT' : 'en'}">${u.switchLabel}</a></div></header><main id="conteudo" class="public-main wrap legal-page" tabindex="-1"><nav class="page-breadcrumb" aria-label="${u.crumbLabel}">${crumbs}</nav><h1>${c.title}</h1><p class="page-lead">${c.lead}</p><p class="legal-updated">${u.updated}: <time datetime="${UPDATED}">${UPDATED}</time></p><p class="legal-note">${u.note}</p>${toc}${body}</main>${legalFooter(lang)}</body></html>
`;
}

// ---- HTML → Markdown (apenas as etiquetas usadas nas fontes) ----
function toMd(html) {
  let s = html.trim();
  s = s.replace(/<table[^>]*>([\s\S]*?)<\/table>/g, (_m, t) => {
    const cap = (/<caption>([\s\S]*?)<\/caption>/.exec(t) || [, ''])[1];
    const rows = [...t.matchAll(/<tr>([\s\S]*?)<\/tr>/g)].map((r) => [...r[1].matchAll(/<t[hd][^>]*>([\s\S]*?)<\/t[hd]>/g)].map((c) => inline(c[1]).replace(/\|/g, '\\|')));
    if (!rows.length) return '';
    const out = [`**${inline(cap)}**`, '', `| ${rows[0].join(' | ')} |`, `|${rows[0].map(() => '---').join('|')}|`, ...rows.slice(1).map((r) => `| ${r.join(' | ')} |`)];
    return '\n\n' + out.join('\n') + '\n\n';
  });
  s = s.replace(/<ul>([\s\S]*?)<\/ul>/g, (_m, l) => '\n\n' + [...l.matchAll(/<li>([\s\S]*?)<\/li>/g)].map((x) => `- ${inline(x[1])}`).join('\n') + '\n\n');
  s = s.replace(/<p>([\s\S]*?)<\/p>/g, (_m, p) => `\n\n${inline(p)}\n\n`);
  return s.replace(/\n{3,}/g, '\n\n').trim();
}
function inline(h) {
  return h.replace(/<strong>([\s\S]*?)<\/strong>/g, '**$1**').replace(/<em>([\s\S]*?)<\/em>/g, '*$1*').replace(/<code>([\s\S]*?)<\/code>/g, '`$1`')
    .replace(/<a [^>]*href="([^"]+)"[^>]*>([\s\S]*?)<\/a>/g, '[$2]($1)').replace(/<[^>]+>/g, '').replace(/&amp;/g, '&').replace(/&lt;/g, '<').replace(/\s+/g, ' ').trim();
}
function markdown(key, lang) {
  const c = docs[key].content[lang], u = ui[lang];
  const head = lang === 'pt'
    ? `> **Versão final proposta — aguarda aprovação do proprietário antes de publicar.** Fonte única em \`marketing/build/legal-*.cjs\`; as páginas do site e este ficheiro são gerados por \`marketing/build/generate-legal.cjs\`. Não é aconselhamento jurídico.`
    : `> **Proposed final version — awaiting owner approval before publication.** Single source in \`marketing/build/legal-*.cjs\`; the website pages and this file are generated by \`marketing/build/generate-legal.cjs\`. Not legal advice.`;
  return `# ${c.title}\n\n${head}\n\n${u.updated}: ${UPDATED}\n\n${c.lead}\n\n` + c.sections.map((s, i) => `## ${i + 1}. ${s.h}\n\n${toMd(s.html)}`).join('\n\n') + '\n';
}

// ---- Modais existentes: conteúdo curto e coerente, com ligação à página permanente ----
const panelKey = { terms: 'terms', cookies: 'cookies', privacy: 'privacy' };
function panel(name, lang) {
  const d = docs[panelKey[name]], c = d.content[lang], u = ui[lang];
  const more = lang === 'pt' ? 'Ler a página completa' : 'Read the full page';
  return `<h2 id="legal-${name}-title">${c.title}</h2><p class="legal-updated">${u.updated}: ${UPDATED}</p><p>${c.lead}</p><p><a class="text-link" href="${d[lang].url}">${more}</a></p>`;
}
function patchPanels(file, lang) {
  let html = fs.readFileSync(file, 'utf8');
  let changed = false;
  for (const name of Object.keys(panelKey)) {
    const re = new RegExp(`(<section data-legal-panel="${name}" aria-labelledby="legal-${name}-title" hidden>)[\\s\\S]*?(</section>)`);
    if (re.test(html)) { html = html.replace(re, (_m, a, b) => a + panel(name, lang) + b); changed = true; }
  }
  // Rodapé da página inicial: botões de minuta → ligações às páginas permanentes.
  for (const name of Object.keys(panelKey)) {
    const re = new RegExp(`<button class="legal-dialog-trigger" type="button" data-legal-document="${name}">[^<]*(?:<span class="draft-mark">[^<]*</span>)?</button>`);
    if (re.test(html)) { html = html.replace(re, `<a href="${docs[panelKey[name]][lang].url}">${docs[panelKey[name]].content[lang].title}</a>`); changed = true; }
  }
  // Rodapés das páginas secundárias.
  const foot = /<footer class="public-footer wrap">[\s\S]*?<\/footer>/;
  if (foot.test(html)) { html = html.replace(foot, legalFooter(lang)); changed = true; }
  if (changed) fs.writeFileSync(file, html);
  return changed;
}

function main() {
  for (const key of Object.keys(docs)) {
    for (const lang of ['pt', 'en']) {
      const dir = path.join(root, docs[key][lang].dir);
      fs.mkdirSync(dir, { recursive: true });
      fs.writeFileSync(path.join(dir, 'index.html'), page(key, lang));
      const mdDir = path.join(repo, 'docs', 'legal', lang === 'pt' ? '' : 'en');
      fs.mkdirSync(mdDir, { recursive: true });
      fs.writeFileSync(path.join(mdDir, `${lang === 'pt' ? docs[key].md : docs[key].mdEn}.md`), markdown(key, lang));
    }
  }
  const pages = [['index.html', 'pt'], ['en/index.html', 'en'], ['guide/index.html', 'pt'], ['trust/index.html', 'pt'], ['feedback/index.html', 'pt'], ['support/index.html', 'pt'],
    ['en/guide/index.html', 'en'], ['en/trust/index.html', 'en'], ['en/feedback/index.html', 'en'], ['en/support/index.html', 'en']];
  // Ativação das páginas definitivas na home e nas páginas de ajuda: SÓ com LEGAL_ACTIVATE_PAGES=1 (decisão do proprietário,
  // depois de validar os textos). Por omissão mantêm-se as minutas e as ligações atuais; as páginas legais novas só são geradas.
  const activate = process.env.LEGAL_ACTIVATE_PAGES === '1';
  if (activate) for (const [f, lang] of pages) patchPanels(path.join(root, f), lang);

  // Referências a documentos que deixam de existir.
  if (activate) for (const [f, from, to] of [
    ['trust/index.html', 'constam do Aviso legal', 'constam da <a href="/privacidade/">Política de privacidade</a>'],
    ['en/trust/index.html', 'are in the Legal notice', 'are in the <a href="/privacy/">Privacy policy</a>']]) {
    const file = path.join(root, f);
    const html = fs.readFileSync(file, 'utf8');
    if (html.includes(from)) fs.writeFileSync(file, html.replace(from, to));
  }

  const sm = path.join(root, 'sitemap.xml');
  let xml = fs.readFileSync(sm, 'utf8');
  for (const key of Object.keys(docs)) for (const lang of ['pt', 'en']) {
    const loc = `<url><loc>https://pocketvault.pt${docs[key][lang].url}</loc></url>`;
    if (!xml.includes(loc)) xml = xml.replace('</urlset>', `${loc}\n</urlset>`);
  }
  fs.writeFileSync(sm, xml);
  // Porta de publicação: nenhum texto com marcas por confirmar pode sair como definitivo.
  const markers = [];
  for (const key of Object.keys(docs)) for (const lang of ['pt', 'en']) {
    const html = fs.readFileSync(path.join(root, docs[key][lang].url.slice(1), 'index.html'), 'utf8');
    for (const m of html.match(/\[(?:A CONFIRMAR|TO CONFIRM)[^\]]*\]/g) ?? []) markers.push(docs[key][lang].url + ' ' + m);
  }
  if (markers.length) {
    console.warn('Marcas por confirmar (' + markers.length + '):\n  ' + markers.join('\n  '));
    if (process.env.LEGAL_FINAL === '1') { console.error('LEGAL_FINAL=1: há dados legais por confirmar; publicação bloqueada.'); process.exit(1); }
  }
  console.log('Páginas legais geradas:', Object.values(docs).flatMap((d) => [d.pt.url, d.en.url]).join(' '));
}
main();
