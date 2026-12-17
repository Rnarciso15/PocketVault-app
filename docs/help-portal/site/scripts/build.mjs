// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { cp, mkdir, readFile, readdir, rm, stat, writeFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { parse } from 'yaml';
import { parseArticleSource, translationIsCurrent, validateArticleSet, validateTranslationPairs } from './content.mjs';
import { locales, messages } from './i18n.mjs';
import { readVttTexts } from './media-lib.mjs';
import { parseReleaseCatalog, publicReleases } from './releases.mjs';
import { build as buildDesignTokens } from '../../../../design-system/tools/build.mjs';
import { extract as extractFooterCss } from '../../../../design-system/tools/extract-footer-css.mjs';
import { renderFooter } from '../../../../design-system/components/footer/render-footer.mjs';

const exec = promisify(execFile);
const here = path.dirname(fileURLToPath(import.meta.url));
const site = path.resolve(here, '..');
const repo = path.resolve(site, '../../..');
const preview = process.argv.includes('--preview');
const arg = name => process.argv[process.argv.indexOf(name) + 1];
const locale = arg('--locale') || 'pt-PT';
if (!locales.includes(locale)) throw new Error(`Idioma inválido: ${locale}`);
const otherLocale = locale === 'pt-PT' ? 'en' : 'pt-PT';
const routePrefix = `/${locale}`;
const output = path.resolve(site, arg('--output') || (preview ? `.generated-preview/${locale}` : `.generated-production/${locale}`));
const content = path.join(repo, 'docs/help-portal/content');
const legacyMedia = ['desktop-create-vault.webp', 'desktop-entries-1440.webp', 'desktop-folders-1440.webp', 'desktop-notes-1440.webp',
  'desktop-criar-cofre-pt-PT-1180.webp', 'desktop-passwords-detalhe-pt-PT-1180.webp', 'desktop-nova-password-pt-PT-1180.webp', 'desktop-notas-editor-pt-PT-1180.webp',
  'desktop-backups-pt-PT-1180.webp', 'desktop-seguranca-pt-PT-1180.webp', 'desktop-definicoes-pt-PT-1180.webp', 'web-password-detalhe-pt-PT-1280.webp', 'web-nova-password-pt-PT-1280.webp'];
// Imagens e vídeos da Ajuda: a lista autorizada vem de docs/help-portal/media/manifest.json (nada fora dela entra no build).
const mediaManifest = JSON.parse(await readFile(path.join(repo, 'docs/help-portal/media/manifest.json'), 'utf8'));
const approvedMedia = new Set([...legacyMedia, ...mediaManifest.images.map(image => image.file)]);
const videoById = new Map(mediaManifest.videos.map(video => [video.id, video]));
// As capturas do Guia (marketing/guide/media) e as do showcase partilham a mesma allowlist por nome.
const mediaDirectories = ['docs/help-portal/media', 'marketing/assets/showcase', 'marketing/guide/media'];
const ui = messages[locale];
const typeLabels = ui.types;
const esc = value => String(value).replace(/[&<>"']/g, char => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]);
const titleCase = value => value.replace(/-/g, ' ').replace(/\b\p{L}/gu, char => char.toLocaleUpperCase(locale));
const urlFor = value => `${routePrefix}/${value ? `${value}/` : ''}`;
// Design System: tokens + nomes históricos + CSS do Help Center + rodapé oficial (por esta ordem de cascata).
async function assembleStyles() {
  const tokens = buildDesignTokens();
  const dsRoot = path.join(repo, 'design-system/components/footer');
  return [tokens.get('tokens.css'), tokens.get('aliases-help.css'), await readFile(path.join(site, 'src/styles.css'), 'utf8'),
    await readFile(path.join(dsRoot, 'footer.base.css'), 'utf8'), extractFooterCss(),
    await readFile(path.join(repo, 'design-system/components/consent/consent.css'), 'utf8'),
    await readFile(path.join(repo, 'design-system/components/legal/legal.css'), 'utf8')].join('\n');
}
const themeColor = JSON.parse(buildDesignTokens().get('tokens.json')).tokens['color.surface.page'].value;
const catalog = parseReleaseCatalog(await readFile(path.join(repo, 'docs/releases/catalog.yml'), 'utf8'));
const releases = publicReleases(catalog).filter(item => item.locales?.[locale]?.status === 'published');

async function filesBelow(folder) {
  const result = [];
  for (const item of await readdir(folder, { withFileTypes: true })) {
    const entry = path.join(folder, item.name);
    if (item.isDirectory()) result.push(...await filesBelow(entry));
    else if (item.isFile() && item.name.endsWith('.md')) result.push(entry);
  }
  return result;
}

const sourceFiles = (await Promise.all(locales.map(item => filesBelow(path.join(content, item))))).flat();
const sourceTexts = new Map(await Promise.all(sourceFiles.map(async file => [file, await readFile(file, 'utf8')])));
const allArticles = await Promise.all(sourceFiles.map(async source => parseArticleSource(sourceTexts.get(source), path.relative(content, source).replaceAll('\\', '/'))));
validateArticleSet(allArticles);
validateTranslationPairs(allArticles);
for (const article of allArticles) for (const source of article.sources) {
  if (path.isAbsolute(source.path) || source.path.split(/[\\/]/).includes('..')) throw new Error(`${article.id}: caminho de fonte inválido`);
  const evidence = path.resolve(repo, source.path);
  if (!evidence.startsWith(`${repo}${path.sep}`) || !(await stat(evidence).catch(() => null))?.isFile()) throw new Error(`${article.id}: fonte local não encontrada: ${source.path}`);
}
const categoryFiles = { 'pt-PT': 'categories.yml', en: 'categories.en.yml' };
const categoriesByLocale = Object.fromEntries(await Promise.all(locales.map(async item => [item, parse(await readFile(path.join(site, 'metadata', categoryFiles[item]), 'utf8')).categories])));
const categories = categoriesByLocale[locale];
const otherCategories = categoriesByLocale[otherLocale];
if (categories.map(item => item.id).sort().join('|') !== otherCategories.map(item => item.id).sort().join('|')) throw new Error('Categorias sem correspondência entre idiomas');
const categoryIds = new Set();
for (const category of categories) {
  if (categoryIds.has(category.id)) throw new Error(`Categoria duplicada: ${category.id}`);
  categoryIds.add(category.id);
  const subcategoryIds = new Set();
  for (const subcategory of category.subcategories ?? []) {
    if (subcategoryIds.has(subcategory.id)) throw new Error(`Subcategoria duplicada: ${subcategory.id}`);
    subcategoryIds.add(subcategory.id);
  }
}
for (const article of allArticles.filter(item => item.locale === locale)) {
  const category = categories.find(item => item.id === article.category);
  if (!category || !(category.subcategories ?? []).some(item => item.id === article.subcategory)) throw new Error(`${article.id}: categoria/subcategoria inválida`);
  for (const relatedId of article.related ?? []) if (!allArticles.some(item => item.id === relatedId)) throw new Error(`${article.id}: artigo relacionado inexistente: ${relatedId}`);
}
const staleTranslations = new Set();
for (const article of allArticles.filter(item => item.translation_source)) {
  const source = allArticles.find(item => item.id === article.translation_source.id && item.locale === article.translation_source.locale);
  const rawSource = sourceFiles.find(file => path.relative(content, file).replaceAll('\\', '/') === source?.sourcePath);
  if (!translationIsCurrent(article, source, rawSource && sourceTexts.get(rawSource))) staleTranslations.add(`${article.locale}:${article.id}`);
}
const publicArticles = allArticles.filter(article => article.status === 'published' && !staleTranslations.has(`${article.locale}:${article.id}`));
let articles = allArticles.filter(article => article.locale === locale && (preview ? ['draft', 'review', 'published'].includes(article.status) : article.status === 'published' && !staleTranslations.has(`${article.locale}:${article.id}`)));
articles.sort((left, right) => left.category.localeCompare(right.category) || left.subcategory.localeCompare(right.subcategory) || left.title.localeCompare(right.title, locale));
for (const article of articles) for (const relatedId of article.related ?? []) if (!articles.some(item => item.id === relatedId)) throw new Error(`${article.id}: artigo relacionado não publicado: ${relatedId}`);
await rm(output, { recursive: true, force: true });
await mkdir(output, { recursive: true });
await mkdir(path.join(output, 'assets'), { recursive: true });
await mkdir(path.join(output, 'media'), { recursive: true });
await writeFile(path.join(output, 'assets/styles.css'), await assembleStyles());
await cp(path.join(site, 'src/main.js'), path.join(output, 'assets/main.js'));
await cp(path.join(site, 'src/consent.js'), path.join(output, 'assets/consent.js'));
await cp(path.join(repo, 'design-system/components/consent/consent-banner.js'), path.join(output, 'assets/consent-banner.js'));
await cp(path.join(site, 'src/legal.js'), path.join(output, 'assets/legal.js'));
for (const file of ['legal-dialog.js', 'legal-content.js']) await cp(path.join(repo, 'design-system/components/legal', file), path.join(output, 'assets', file));
await cp(path.join(site, 'src/404-locale.js'), path.join(output, 'assets/404-locale.js'));
await cp(path.join(site, 'src/search.svg'), path.join(output, 'assets/search.svg'));
await cp(path.join(repo, 'marketing/assets/favicon.webp'), path.join(output, 'favicon.webp'));
await cp(path.join(repo, 'branding/social/linkedin-in.png'), path.join(output, 'linkedin-in.png'));
await cp(path.join(repo, 'marketing/assets/buy-me-a-coffee.png'), path.join(output, 'buy-me-a-coffee.png'));
for (const media of approvedMedia) if (articles.some(article => article.html.includes(`/media/${media}`))) {
  const directory = mediaDirectories.find(candidate => existsSync(path.join(repo, candidate, media)));
  if (!directory) throw new Error(`Imagem aprovada em falta: ${media}`);
  await cp(path.join(repo, directory, media), path.join(output, 'media', media));
}

// Vídeos usados pelos artigos (blocos ```video com o id do manifesto): copiam-se o WebM, o MP4, o poster e as legendas.
const videoIdsOf = article => [...article.body.matchAll(/```video\r?\n([a-z0-9-]+)\r?\n```/g)].map(match => match[1]);
for (const article of articles) for (const id of videoIdsOf(article)) {
  const video = videoById.get(id);
  if (!video) throw new Error(`${article.id}: vídeo fora do manifesto: ${id}`);
  const folder = path.resolve(repo, 'docs/help-portal/media', video.dir);
  for (const suffix of ['.webm', '.mp4', '-poster.webp', '.pt-PT.vtt', '.en.vtt']) {
    const source = path.join(folder, `${video.base}${suffix}`);
    if (!existsSync(source)) throw new Error(`${article.id}: ficheiro de vídeo em falta: ${video.base}${suffix}`);
    await cp(source, path.join(output, 'media', `${video.base}${suffix}`));
  }
}

const articleByPath = new Map(allArticles.filter(article => article.locale === locale).map(article => [article.sourcePath.slice(locale.length + 1), article]));
// Em pré-visualização, os rascunhos também têm seletor de idioma (para rever as traduções); em produção só os publicados.
const articleById = id => (preview ? allArticles.filter(article => ['draft', 'review', 'published'].includes(article.status) && !staleTranslations.has(`${article.locale}:${article.id}`)) : publicArticles).find(article => article.id === id && article.locale === otherLocale);
const categoryPath = category => `${routePrefix}/${esc(category.slug ?? category.id)}/`;
const localizedAltLinks = values => Object.entries(values ?? {}).map(([lang, url]) => url ? `<link rel="alternate" hreflang="${lang}" href="https://help.pocketvault.pt${esc(url)}">` : '').join('');
const nav = categories.map(category => {
  const groups = (category.subcategories ?? []).map(subcategory => {
    const members = articles.filter(article => article.category === category.id && article.subcategory === subcategory.id);
    return `<div class="nav-subgroup"><h3>${esc(subcategory.title)}</h3>${members.length ? members.map(article => `<a href="${urlFor(article.slug)}">${esc(article.title)}</a>`).join('') : `<p class="muted">${ui.notAvailable}</p>`}</div>`;
  }).join('');
  return `<details class="nav-group" open><summary>${esc(category.title)}</summary>${groups}</details>`;
}).join('');

function shell({ title, description, body, toc = [], article = false, canonical = urlFor(), alternate = null, home = false, notFound = false }) {
  const right = article && toc.length ? `<aside class="toc" aria-label="${ui.toc}"><h2>${ui.toc}</h2><nav>${toc.map(item => `<a class="level-${item.level}" href="#${esc(item.id)}">${esc(item.title)}</a>`).join('')}</nav></aside>` : '<aside class="toc toc-empty"></aside>';
  const alternateLinks = alternate ? localizedAltLinks(locale === 'pt-PT' ? { 'pt-PT': canonical, en: alternate } : { 'pt-PT': alternate, en: canonical }) : '';
  const languageLabel = `${otherLocale === 'pt-PT' ? 'PT' : 'EN'} — ${ui.otherLangName}`;
  const switchLabel = alternate ? languageLabel : `${languageLabel} — ${ui.unavailable}`;
  const otherChoice = alternate
    ? `<a lang="${otherLocale}" href="${esc(alternate)}" aria-label="${esc(switchLabel)}">${otherLocale === 'pt-PT' ? 'PT' : 'EN'}</a>`
    : `<span role="link" lang="${otherLocale}" aria-disabled="true" title="${ui.unavailable}" aria-label="${esc(switchLabel)}">${otherLocale === 'pt-PT' ? 'PT' : 'EN'}<small class="visually-hidden"> — ${ui.unavailable}</small></span>`;
  const languageSwitch = `<nav class="language-switch" aria-label="${ui.language}"><span lang="${locale}" aria-current="page">${locale === 'pt-PT' ? 'PT' : 'EN'}</span>${otherChoice}</nav>`;
  const articleRoute = locale === 'pt-PT' ? 'artigos' : 'articles';
  const releaseRoute = locale === 'pt-PT' ? 'versoes' : 'releases';
  const gettingStarted = categories.find(item => item.id === 'comecar');
  const security = categories.find(item => item.id === 'seguranca');

  return `<!doctype html><html lang="${locale}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><meta name="description" content="${esc(description)}"><meta property="og:title" content="${esc(title)} · ${ui.titleSuffix}"><meta property="og:description" content="${esc(description)}"><meta property="og:type" content="${article ? 'article' : 'website'}"><meta property="og:locale" content="${locale === 'pt-PT' ? 'pt_PT' : 'en_GB'}"><meta property="og:url" content="https://help.pocketvault.pt${esc(canonical)}"><meta name="theme-color" content="${themeColor}"><meta name="color-scheme" content="dark"><link rel="canonical" href="https://help.pocketvault.pt${esc(canonical)}">${alternateLinks}${preview || notFound ? '<meta name="robots" content="noindex,nofollow">' : ''}<title>${esc(title)} · ${ui.titleSuffix}</title><link rel="icon" href="${routePrefix}/favicon.webp" type="image/webp"><link rel="stylesheet" href="${routePrefix}/assets/styles.css"><script src="${routePrefix}/assets/main.js" defer></script><script type="module" src="${routePrefix}/assets/consent.js"></script><script type="module" src="${routePrefix}/assets/legal.js"></script>${notFound ? `<script src="${routePrefix}/assets/404-locale.js" defer></script>` : ''}</head><body>${preview ? `<div class="preview-banner">${ui.preview}</div>` : ''}<a class="skip" href="#conteudo">${ui.skip}</a><header class="topbar"><button class="menu-button" aria-label="${ui.menuOpen}" aria-expanded="false" aria-controls="sidebar"><span class="menu-icon" aria-hidden="true"></span></button><a class="brand" href="/${locale}/"><img src="${routePrefix}/favicon.webp" alt=""><span>Pocket<span class="brand-vault">Vault</span><small>${ui.brandSubtitle}</small></span></a><nav class="nav-links" aria-label="${ui.shortcuts}"><a href="${urlFor(articleRoute)}">${ui.articles}</a><a href="${categoryPath(gettingStarted)}">${ui.gettingStarted}</a><a href="${categoryPath(security)}">${ui.security}</a><a href="${urlFor(releaseRoute)}">${ui.releases}</a></nav>${languageSwitch}<div class="search" role="search" aria-label="${ui.searchLabel}"><label for="search" class="visually-hidden">${ui.searchLabel}</label><input id="search" type="search" maxlength="100" placeholder="${ui.searchPlaceholder}" autocomplete="off"><kbd>⌘ K</kbd><div id="search-results" class="search-results" hidden></div></div><button class="search-toggle" type="button" aria-label="${ui.searchToggle}" aria-controls="sidebar"><span class="search-icon" aria-hidden="true"></span></button></header><div class="layout${home ? ' home' : ''}"><aside id="sidebar" class="sidebar" aria-label="${ui.navigation}"><div class="search mobile-search" role="search" aria-label="${ui.searchLabel}"><label for="mobile-search" class="visually-hidden">${ui.searchLabel}</label><input id="mobile-search" data-mobile-search type="search" maxlength="100" placeholder="${ui.searchPlaceholder}" autocomplete="off"><div class="search-results" hidden></div></div><a class="home-link" href="/${locale}/">${ui.home}</a>${nav}<a class="all-articles" href="${urlFor(articleRoute)}">${ui.allArticles}</a><a class="all-articles" href="${urlFor(releaseRoute)}">${ui.releases}</a></aside><main id="conteudo" class="content"><div class="breadcrumbs"><a href="/${locale}/">${ui.help}</a><span aria-hidden="true">/</span><span>${esc(title)}</span></div>${body}</main>${right}</div>${renderFooter({ lang: locale, context: 'help', logoSrc: `${routePrefix}/favicon.webp`, brandHref: `/${locale}/` })}<dialog id="viewer" aria-label="${ui.viewer}"><div class="viewer-bar"><div class="viewer-tools" role="group" aria-label="${ui.zoom}"><button type="button" data-zoom-out aria-label="${ui.zoomOut}">−</button><output data-zoom-level aria-live="polite">100%</output><button type="button" data-zoom-in aria-label="${ui.zoomIn}">+</button><button type="button" data-zoom-fit>${ui.fit}</button></div><button class="viewer-close" type="button">${ui.close}</button></div><div class="viewer-stage" tabindex="0" role="group" aria-label="${ui.viewer}"><img alt=""></div></dialog><div id="live-status" class="visually-hidden" role="status" aria-live="polite" aria-atomic="true"></div></body></html>`;
}

async function articleHtml(article) {
  let html = article.html;
  for (const match of article.body.matchAll(/!\[([^\]]*)\]\(([^)]+)\)/g)) {
    const [, alt, rawTarget] = match;
    const imagePath = rawTarget.replace(/\s+"[^"]*"\s*$/, ''); // a legenda opcional (título Markdown) não faz parte do caminho
    const name = path.posix.basename(imagePath);
    if (!alt.trim() || !imagePath.startsWith('/media/') || !approvedMedia.has(name)) throw new Error(`${article.id}: imagem sem alt ou fora da allowlist: ${imagePath}`);
  }
  // Uma imagem sozinha num parágrafo passa a <figure>: o título Markdown (![alt](src "legenda")) vira <figcaption>; as dimensões vêm do manifesto.
  const imageInfo = new Map(mediaManifest.images.map(image => [image.file, image]));
  html = html.replace(/<p><img src="\/media\/([^"]+)" alt="([^"]*)"(?: title="([^"]*)")?><\/p>/g, (whole, name, alt, caption) => {
    const info = imageInfo.get(name);
    const size = info ? ` width="${info.width}" height="${info.height}"` : '';
    return `<figure class="shot"><img src="/media/${name}" alt="${alt}"${size} loading="lazy" decoding="async">${caption ? `<figcaption>${caption}</figcaption>` : ''}</figure>`;
  });
  for (const id of videoIdsOf(article)) {
    const video = videoById.get(id);
    const prefix = `${routePrefix}/media/${video.base}`;
    const title = video.title[locale];
    const kindNote = video.kind === 'render-sequence' ? ui.videoSequenceNote : ui.videoRecordingNote;
    const transcript = (await readVttTexts(path.join(repo, 'docs/help-portal/media', video.dir, `${video.base}.${locale}.vtt`))).map(line => `<li>${esc(line)}</li>`).join('');
    const tracks = [locale, otherLocale].map((code, index) => `<track kind="captions" src="${prefix}.${code}.vtt" srclang="${code}" label="${code === 'pt-PT' ? 'Português (Portugal)' : 'English'}"${index === 0 ? ' default' : ''}>`).join('');
    const figure = `<figure class="help-video"><video controls preload="none" playsinline width="${video.width}" height="${video.height}" poster="${prefix}-poster.webp" aria-label="${esc(title)}"><source src="${prefix}.webm" type="video/webm"><source src="${prefix}.mp4" type="video/mp4">${tracks}<p>${ui.videoFallback}</p></video><figcaption><strong>${esc(title)}</strong> · ${video.duration} s · ${ui.videoNoAudio} ${kindNote}</figcaption><details class="video-transcript"><summary>${ui.videoTranscript}</summary><ol>${transcript}</ol></details></figure>`;
    html = html.replace(/<pre><code class="language-video">[\s\S]*?<\/code><\/pre>/, figure);
  }
  html = html.replace(/href="([^"]+\.md)(#[^"]*)?"/g, (whole, link, fragment = '') => {
    const targetPath = path.posix.normalize(path.posix.join(path.posix.dirname(article.sourcePath.slice(locale.length + 1)), link));
    const target = articleByPath.get(targetPath);
    if (!target || !articles.includes(target)) throw new Error(`${article.id}: ligação local inválida ou indisponível: ${link}`);
    return `href="${urlFor(target.slug)}${fragment}"`;
  });
  html = html.replaceAll('src="/media/', `src="${routePrefix}/media/`);
  html = html.replace(/<blockquote>(\s*<p><strong>([^<]*)<\/strong>)/g, (whole, rest, label) => {
    const kind = /draft status/i.test(label) ? 'draft' : /limit|aviso|aten|risco|warning|caution/i.test(label) ? 'warning' : /rascunho|estado deste texto/i.test(label) ? 'draft' : 'note';
    const title = { warning: ui.warning, draft: ui.editorial, note: ui.note }[kind];
    return `<blockquote class="callout callout-${kind}" data-title="${title}">${rest}`;
  });
  for (const match of article.body.matchAll(/```mermaid\r?\n([\s\S]*?)```/g)) {
    const source = match[1].trim();
    const key = `${article.id}-${locale}-${match.index}`.replace(/[^A-Za-z0-9-]/g, '-');
    const svgPath = path.join(output, 'assets', `${key}.svg`);
    const temporary = path.join(site, '.temp');
    await mkdir(temporary, { recursive: true });
    const input = path.join(temporary, `${key}.mmd`);
    const config = path.join(temporary, 'mermaid.json');
    const puppeteer = path.join(temporary, 'puppeteer.json');
    await writeFile(input, source, 'utf8');
    await writeFile(config, JSON.stringify({ securityLevel: 'strict', htmlLabels: false, theme: 'base', themeVariables: { background: '#222428', primaryColor: '#2d3036', primaryTextColor: '#f2f5fa', primaryBorderColor: '#79b8ff', lineColor: '#9bcaff', secondaryColor: '#282a2f', secondaryTextColor: '#f2f5fa', tertiaryColor: '#222428', tertiaryTextColor: '#f2f5fa', textColor: '#f2f5fa', nodeTextColor: '#f2f5fa', edgeLabelBackground: '#222428', noteBkgColor: '#33291a', noteTextColor: '#f2f5fa', clusterBkg: '#282a2f', clusterBorder: '#464a52', titleColor: '#f2f5fa' } }));
    const browser = process.env.PUPPETEER_EXECUTABLE_PATH || 'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe';
    await writeFile(puppeteer, JSON.stringify({ executablePath: browser, args: ['--disable-gpu'] }));
    const cli = path.join(site, 'node_modules/@mermaid-js/mermaid-cli/src/cli.js');
    await exec(process.execPath, [cli, '-i', input, '-o', svgPath, '-c', config, '-p', puppeteer, '-b', 'transparent'], { timeout: 120000, windowsHide: true });
    const svg = await readFile(svgPath, 'utf8');
    if (/<script|foreignObject|on[a-z]+\s*=|(?:href|src)\s*=\s*["'](?:https?:|javascript:|data:)/i.test(svg)) throw new Error(`Mermaid SVG inseguro: ${article.id}`);
    const figure = `<figure class="diagram"><div class="diagram-scroll" tabindex="0" role="group" aria-label="${ui.diagramScroll}"><img src="${routePrefix}/assets/${key}.svg" alt="${ui.diagramLabel}: ${esc(article.title)}"></div><figcaption><span class="cap">${ui.diagramLabel} · ${esc(article.title)}</span><span class="scroll-hint">${ui.diagramHint}</span><button type="button" data-zoom aria-label="${ui.zoomDiagram}">${ui.zoomDiagram}</button></figcaption></figure>`;
    html = html.replace(/<pre><code class="language-mermaid">[\s\S]*?<\/code><\/pre>/, figure);
  }
  return html;
}

for (const article of articles) {
  if (article.status !== 'published' && !preview) throw new Error(`Estado público inválido: ${article.id}`);
  const categoryLabel = categories.find(category => category.id === article.category)?.title ?? titleCase(article.category);
  const related = (article.related ?? []).map(id => articles.find(candidate => candidate.id === id)).filter(Boolean);
  const relatedHtml = related.length ? `<section class="related"><h2>${ui.related}</h2>${related.map(item => `<a href="${urlFor(item.slug)}">${esc(item.title)}</a>`).join('')}</section>` : '';
  const position = articles.indexOf(article);
  const [before, after] = [articles[position - 1], articles[position + 1]];
  const pagerHtml = before || after ? `<nav class="pager" aria-label="${ui.previous} / ${ui.next}">${before ? `<a class="prev" rel="prev" href="${urlFor(before.slug)}"><small>${ui.previous}</small>${esc(before.title)}</a>` : ''}${after ? `<a class="next" rel="next" href="${urlFor(after.slug)}"><small>${ui.next}</small>${esc(after.title)}</a>` : ''}</nav>` : '';
  const isStale = staleTranslations.has(`${article.locale}:${article.id}`);
  const alternateArticle = articleById(article.id);
  const alternate = alternateArticle ? `/${otherLocale}/${alternateArticle.slug}/` : null;
  const articleState = isStale ? `<p class="draft-label">${ui.stale}</p>` : article.status !== 'published' ? `<p class="draft-label">${ui.draft}</p>` : '';
  const body = `<article itemscope itemtype="https://schema.org/TechArticle"><meta itemprop="headline" content="${esc(article.title)}"><meta itemprop="description" content="${esc(article.description)}"><meta itemprop="inLanguage" content="${locale}"><div class="eyebrow">${esc(categoryLabel)} · ${esc(typeLabels[article.type] ?? article.type)}</div><h1>${esc(article.title)}</h1><p class="lede">${esc(article.description)}</p>${articleState}<div class="article-actions"><button data-copy-link>${ui.copyLink}</button><button data-copy-markdown="${urlFor(article.slug).slice(0, -1)}.md">${ui.copyMarkdown}</button></div><div class="article-body">${await articleHtml(article)}</div>${relatedHtml}${pagerHtml}<div class="article-meta"><span>${ui.reviewed}: ${esc(article.reviewed)}</span><span>${ui.platforms}: ${esc((article.platforms ?? []).join(', ') || ui.unspecified)}</span></div></article>`;
  const dir = path.join(output, article.slug);
  await mkdir(dir, { recursive: true });
  await writeFile(path.join(dir, 'index.html'), shell({ title: article.title, description: article.description, body, toc: article.toc, article: true, canonical: urlFor(article.slug), alternate }), 'utf8');
  const publicMeta = { id: article.id, title: article.title, slug: article.slug, description: article.description, category: article.category, subcategory: article.subcategory, tags: article.tags ?? [], type: article.type, locale: article.locale, platforms: article.platforms ?? [], plans: article.plans ?? [], status: article.status, reviewed: article.reviewed };
  const markdownBody = article.body.replace(/```video\r?\n([a-z0-9-]+)\r?\n```/g, (whole, id) => `${ui.videoLabel}: ${videoById.get(id).title[locale]} (https://help.pocketvault.pt${routePrefix}/media/${id}.mp4)`).replace(/\]\(([^)]+\.md)(#[^)]*)?\)/g, (whole, link, fragment = '') => {
    const targetPath = path.posix.normalize(path.posix.join(path.posix.dirname(article.sourcePath.slice(locale.length + 1)), link));
    const target = articleByPath.get(targetPath);
    if (!target || !articles.includes(target)) throw new Error(`${article.id}: ligação Markdown sem destino público: ${link}`);
    return `](https://help.pocketvault.pt/${locale}/${target.slug}.md${fragment})`;
  });
  const publicMarkdown = `---\n${Object.entries(publicMeta).map(([key, value]) => `${key}: ${JSON.stringify(value)}`).join('\n')}\n---\n\n${markdownBody}`;
  await writeFile(path.join(output, `${article.slug}.md`), publicMarkdown, 'utf8');
}

const articleRoute = locale === 'pt-PT' ? 'artigos' : 'articles';
const releaseRoute = locale === 'pt-PT' ? 'versoes' : 'releases';
const releaseDetailPath = release => `${routePrefix}/${releaseRoute}/${encodeURIComponent(release.version)}/`;
const releaseAlternate = release => `/${otherLocale}/${otherLocale === 'pt-PT' ? 'versoes' : 'releases'}/${encodeURIComponent(release.version)}/`;
const cards = articles.map(article => `<a class="article-card" href="${urlFor(article.slug)}"><span>${esc(categories.find(item => item.id === article.category)?.title ?? titleCase(article.category))}</span><h2>${esc(article.title)}</h2><p>${esc(article.description)}</p>${article.status !== 'published' ? `<small>${ui.draft}</small>` : ''}</a>`).join('');
const categoryCards = categories.map(category => {
  const count = articles.filter(article => article.category === category.id).length;
  return `<a class="article-card" href="${categoryPath(category)}"><span>${ui.category}</span><h3>${esc(category.title)}</h3><p>${esc(category.description)}</p><small class="count">${count} ${count === 1 ? ui.articleCountOne : ui.articleCountMany}</small></a>`;
}).join('');
const quickLinks = articles.filter(article => article.category === 'comecar').slice(0, 3).map(article => `<a href="${urlFor(article.slug)}">${esc(article.title)}</a>`).join('');
const popular = articles.slice(0, 4).map(article => `<a href="${urlFor(article.slug)}"><span>${esc(article.title)}</span></a>`).join('');
const troubleshooting = articles.filter(article => ['troubleshooting', 'faq', 'limitations'].includes(article.type)).slice(0, 4).map(article => `<a href="${urlFor(article.slug)}"><span>${esc(article.title)}</span></a>`).join('');
const releaseCard = (release, latest) => {
  const text = release.locales[locale];
  const date = new Intl.DateTimeFormat(locale, { dateStyle: 'long', timeZone: 'UTC' }).format(new Date(release.publishedAt));
  return `<article class="article-card release-card" data-release-card data-platforms="${esc(release.platforms.join('|'))}"><span>${latest ? ui.latestPrerelease : ui.release} · ${esc(release.product)}</span><h2><a href="${releaseDetailPath(release)}">${esc(text.title)}</a></h2><p>${esc(text.description)}</p><div class="release-card-meta"><span>${esc(release.version)}</span><time datetime="${esc(release.publishedAt)}">${date}</time></div><a class="release-link" href="${esc(release.releaseUrl)}" rel="noopener">${ui.officialRelease}</a></article>`;
};
const homeBody = `<section class="hero"><div class="hero-main"><div class="eyebrow">${ui.heroEyebrow}</div><h1>${ui.heroTitle}</h1><p>${ui.heroText}</p><div class="search hero-search" role="search" aria-label="${ui.heroSearchLabel}"><label for="hero-search" class="visually-hidden">${ui.heroSearchLabel}</label><input id="hero-search" data-hero-search type="search" maxlength="100" placeholder="${ui.heroSearchPlaceholder}"><kbd>Ctrl K</kbd><div class="search-results" hidden></div></div><div class="hero-hints"><span>${ui.try}</span><a href="${categoryPath(categories.find(item => item.id === 'comecar'))}">${ui.gettingStarted}</a><a href="${categoryPath(categories.find(item => item.id === 'seguranca'))}">${ui.security}</a><a href="${categoryPath(categories.find(item => item.id === 'cofre-local'))}">${categories.find(item => item.id === 'cofre-local').title}</a></div></div>${quickLinks ? `<aside class="hero-aside" aria-label="${ui.start}"><h2>${ui.start}</h2><div class="quick">${quickLinks}</div></aside>` : ''}</section>`
  + `<section class="section"><div class="section-heading"><div><div class="eyebrow">${ui.browse}</div><h2>${ui.categories}</h2></div><a href="${urlFor(articleRoute)}">${ui.allArticles}</a></div><div class="card-grid three">${categoryCards}</div></section>`
  + (quickLinks ? `<section class="section quick-section"><div class="section-heading"><div><div class="eyebrow">${ui.gettingStarted}</div><h2>${ui.start}</h2></div></div><div class="quick">${quickLinks}</div></section>` : '')
  + (popular ? `<section class="section"><div class="section-heading"><div><div class="eyebrow">${ui.reading}</div><h2>${ui.featured}</h2></div></div><div class="card-grid">${cards.split('</a>').slice(0, 4).filter(Boolean).map(card => `${card}</a>`).join('')}</div></section>` : `<section class="section"><div class="empty-state"><h2>${ui.emptyHeading}</h2><p>${ui.emptyText}</p></div></section>`)
  + (troubleshooting ? `<section class="section"><div class="section-heading"><div><div class="eyebrow">${ui.frequentProblems}</div><h2>${ui.limitsAndTroubleshooting}</h2></div></div><div class="faq-list">${troubleshooting}</div></section>` : '')
  + (releases.length ? `<section class="section"><div class="section-heading"><div><div class="eyebrow">${ui.latest}</div><h2>${ui.releases}</h2></div><a href="${urlFor(releaseRoute)}">${ui.previousReleases}</a></div><div class="card-grid">${releaseCard(releases[0], true)}</div></section>` : '');
await writeFile(path.join(output, 'index.html'), shell({ title: ui.home, description: ui.heroText, body: homeBody, home: true, alternate: `/${otherLocale}/` }), 'utf8');
const listBody = `<div class="eyebrow">${ui.library}</div><h1>${ui.articlesTitle}</h1><div class="card-grid">${cards || `<p>${ui.noPublicDocs}</p>`}</div>`;
const articleListAlternate = `/${otherLocale}/${otherLocale === 'pt-PT' ? 'artigos' : 'articles'}/`;
await mkdir(path.join(output, articleRoute), { recursive: true });
await writeFile(path.join(output, `${articleRoute}/index.html`), shell({ title: ui.articlesTitle, description: ui.articlesDescription, body: listBody, canonical: urlFor(articleRoute), alternate: articleListAlternate }), 'utf8');
for (const category of categories) {
  const members = articles.filter(article => article.category === category.id);
  const otherCategory = otherCategories.find(item => item.id === category.id);
  const alternate = otherCategory ? `/${otherLocale}/${otherCategory.slug ?? otherCategory.id}/` : null;
  const body = `<div class="eyebrow">${ui.category}</div><h1>${esc(category.title)}</h1><p class="lede">${esc(category.description)}</p><div class="card-grid">${members.map(article => `<a class="article-card" href="${urlFor(article.slug)}"><h2>${esc(article.title)}</h2><p>${esc(article.description)}</p></a>`).join('') || `<p>${ui.noCategoryArticles}</p>`}</div>`;
  await mkdir(path.join(output, category.slug ?? category.id), { recursive: true });
  await writeFile(path.join(output, category.slug ?? category.id, 'index.html'), shell({ title: category.title, description: category.description, body, canonical: categoryPath(category), alternate }), 'utf8');
}

const releaseListBody = releases.length ? `<div class="eyebrow">${ui.releaseNotes}</div><h1>${ui.releasesTitle}</h1><p class="lede">${ui.releasesDescription}</p><div class="release-filters"><label for="release-platform">${ui.platformFilter}<select id="release-platform" data-platform-filter><option value="all">${ui.allPlatforms}</option>${[...new Set(releases.flatMap(item => item.platforms))].map(platform => `<option value="${esc(platform)}">${esc(platform)}</option>`).join('')}</select></label><label for="release-search">${ui.releaseSearch}<input id="release-search" type="search" data-release-search maxlength="100" autocomplete="off"></label></div><h2>${ui.latest}</h2><div class="card-grid">${releaseCard(releases[0], true)}</div><h2>${ui.previousReleases}</h2><div class="card-grid" data-release-list>${releases.slice(1).map(item => releaseCard(item, false)).join('') || `<p>${ui.noOlderReleases}</p>`}</div><p class="muted" data-release-empty hidden>${ui.noReleaseMatches}</p>` : `<div class="eyebrow">${ui.releaseNotes}</div><h1>${ui.releasesTitle}</h1><p class="lede">${ui.versionUnavailable}</p>`;
await mkdir(path.join(output, releaseRoute), { recursive: true });
await writeFile(path.join(output, releaseRoute, 'index.html'), shell({ title: ui.releasesTitle, description: ui.releasesDescription, body: releaseListBody, canonical: urlFor(releaseRoute), alternate: `/${otherLocale}/${otherLocale === 'pt-PT' ? 'versoes' : 'releases'}/` }), 'utf8');
for (let index = 0; index < releases.length; index++) {
  const release = releases[index];
  const text = release.locales[locale];
  const list = (items, label) => items.length ? `<section><h2>${label}</h2><ul>${items.map(item => `<li>${esc(item)}</li>`).join('')}</ul></section>` : '';
  const changes = Object.entries(text.changes).map(([type, items]) => list(items, ui.changes[type])).join('');
  const assetLinks = release.assets.map(asset => `<li><a href="${esc(asset.url)}" rel="noopener">${esc(asset.name)}</a>${asset.name === 'PocketVaultSetup.exe' ? ` · ${ui.sha256}: <code>${esc(asset.sha256)}</code>` : ''}</li>`).join('');
  const date = new Intl.DateTimeFormat(locale, { dateStyle: 'long', timeZone: 'UTC' }).format(new Date(release.publishedAt));
  const releaseState = release.status === 'prerelease' ? ui.latestPrerelease : ui.published;
  const releaseBody = `<article class="release-detail"><div class="eyebrow">${esc(releaseState)} · ${esc(release.product)}</div><h1>${esc(text.title)}</h1><p class="lede">${esc(text.description)}</p><dl class="release-meta"><dt>${ui.release}</dt><dd>${esc(release.version)}</dd><dt>${ui.releaseStatus}</dt><dd>${esc(releaseState)}</dd><dt>${ui.releaseDate}</dt><dd><time datetime="${esc(release.publishedAt)}">${date}</time></dd><dt>${ui.platforms}</dt><dd>${esc(release.platforms.join(', '))}</dd><dt>${ui.distribution}</dt><dd>${esc(release.channel)}</dd><dt>${ui.tag}</dt><dd><a href="${esc(release.releaseUrl)}" rel="noopener">${esc(release.tag)}</a></dd></dl><section><h2>${ui.releaseNotes}</h2>${changes || `<p>${locale === 'pt-PT' ? 'O anúncio original não contém notas detalhadas por categoria.' : 'The original announcement does not include itemized change notes.'}</p>`}</section>${list(text.knownIssues, ui.knownIssues)}${list(text.limitations, ui.limitations)}${list(text.breakingChanges, ui.breakingChanges)}<section><h2>${ui.update}</h2><p>${esc(text.updateInstructions)}</p></section><section><h2>${ui.download}</h2><ul>${assetLinks}</ul><p><a class="button" href="${esc(release.releaseUrl)}" rel="noopener">${ui.officialRelease}</a></p></section></article>`;
  const detailPath = releaseDetailPath(release);
  const releaseIndex = releases.indexOf(release);
  const older = releases[releaseIndex + 1];
  const newer = releases[releaseIndex - 1];
  const pager = older || newer ? `<nav class="pager" aria-label="${ui.previous} / ${ui.next}">${older ? `<a class="prev" rel="prev" href="${releaseDetailPath(older)}"><small>${ui.previous}</small>${esc(older.version)}</a>` : ''}${newer ? `<a class="next" rel="next" href="${releaseDetailPath(newer)}"><small>${ui.next}</small>${esc(newer.version)}</a>` : ''}</nav>` : '';
  await mkdir(path.join(output, releaseRoute, release.version), { recursive: true });
  await writeFile(path.join(output, releaseRoute, release.version, 'index.html'), shell({ title: text.title, description: text.description, body: `${releaseBody}${pager}`, canonical: detailPath, alternate: releaseAlternate(release) }), 'utf8');
  const markdown = `# ${text.title}\n\n${text.description}\n\n- Product: ${release.product}\n- Version: ${release.version}\n- Published: ${release.publishedAt}\n- Status: ${release.status}\n- Platform: ${release.platforms.join(', ')}\n- Distribution: ${release.channel}\n- Git tag: ${release.tag}\n- Official release: ${release.releaseUrl}\n\n## Release notes\n\n${Object.entries(text.changes).map(([type, items]) => `### ${ui.changes[type]}\n\n${items.length ? items.map(item => `- ${item}`).join('\n') : '- No itemized changes published.'}`).join('\n\n')}\n\n## ${ui.knownIssues}\n\n${text.knownIssues.length ? text.knownIssues.map(item => `- ${item}`).join('\n') : '- None listed in the official notes.'}\n\n## ${ui.limitations}\n\n${text.limitations.map(item => `- ${item}`).join('\n')}\n\n## ${ui.update}\n\n${text.updateInstructions}\n\n## ${ui.download}\n\n${release.assets.map(asset => `- [${asset.name}](${asset.url})${asset.name === 'PocketVaultSetup.exe' ? ` — SHA-256: \`${asset.sha256}\`` : ''}`).join('\n')}\n`;
  await writeFile(path.join(output, releaseRoute, `${release.version}.md`), markdown, 'utf8');
}
const notFoundBody = `<div class="eyebrow">${ui.notFoundEyebrow}</div><h1>${ui.notFoundHeading}</h1><p class="lede">${ui.notFoundText}</p><a class="button" href="/${locale}/">${ui.goHome}</a>`;
await writeFile(path.join(output, '404.html'), shell({ title: ui.notFoundTitle, description: ui.notFoundDescription, body: notFoundBody, canonical: `/${locale}/404.html`, alternate: `/${otherLocale}/404.html`, notFound: true }), 'utf8');
const search = articles.map(article => ({ type: 'article', title: article.title, slug: article.slug, description: article.description, category: categories.find(item => item.id === article.category)?.title ?? article.category, terms: [...(article.tags ?? []), ...(article.keywords ?? []), ...(article.synonyms ?? []), article.plainText].join(' ') }));
for (const release of releases) search.push({ type: 'release', title: release.locales[locale].title, slug: `${releaseRoute}/${release.version}`, description: release.locales[locale].description, category: ui.releases, terms: [release.version, release.tag, release.product, ...release.platforms, ...Object.values(release.locales[locale].changes).flat()].join(' ') });
await writeFile(path.join(output, 'search-index.json'), JSON.stringify(search), 'utf8');
const base = 'https://help.pocketvault.pt';
const articleIds = [...new Set(publicArticles.map(article => article.id))];
const articleGroups = articleIds.map(id => {
  const variants = publicArticles.filter(article => article.id === id);
  return variants.map(article => ({ lang: article.locale, url: `${base}/${article.locale}/${article.slug}/` }));
});
const routeGroups = [
  locales.map(lang => ({ lang, url: `${base}/${lang}/` })),
  locales.map(lang => ({ lang, url: `${base}/${lang}/${lang === 'pt-PT' ? 'artigos' : 'articles'}/` })),
  locales.map(lang => ({ lang, url: `${base}/${lang}/${lang === 'pt-PT' ? 'versoes' : 'releases'}/` })),
  ...categories.map(category => locales.map(lang => { const item = categoriesByLocale[lang].find(entry => entry.id === category.id); return { lang, url: `${base}/${lang}/${item.slug ?? item.id}/` }; })),
  ...articleGroups,
  ...publicReleases(catalog).map(release => locales.filter(lang => release.locales?.[lang]?.status === 'published').map(lang => ({ lang, url: `${base}/${lang}/${lang === 'pt-PT' ? 'versoes' : 'releases'}/${encodeURIComponent(release.version)}/` })))
].filter(group => group.length);
const sitemap = `<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">${preview ? '' : routeGroups.map(group => group.map(page => `<url><loc>${esc(page.url)}</loc>${group.map(alt => `<xhtml:link rel="alternate" hreflang="${esc(alt.lang)}" href="${esc(alt.url)}"/>`).join('')}</url>`).join('')).join('')}</urlset>`;
await writeFile(path.join(output, 'sitemap.xml'), sitemap, 'utf8');
await writeFile(path.join(output, 'robots.txt'), preview ? 'User-agent: *\nDisallow: /\n' : `User-agent: *\nAllow: /\nSitemap: ${base}/sitemap.xml\n`, 'utf8');
const llms = preview ? `# ${ui.preview}\n` : `${ui.indexTitle}\n\n${ui.indexIntro}\n\n## ${ui.articlesTitle}\n\n${articles.map(article => `- [${article.title}](${base}/${locale}/${article.slug}/): ${article.description}`).join('\n')}\n\n## ${ui.releasesTitle}\n\n${releases.map(release => `- [${release.locales[locale].title}](${base}/${locale}/${releaseRoute}/${release.version}/): ${release.locales[locale].description}`).join('\n')}\n`;
await writeFile(path.join(output, 'llms.txt'), llms, 'utf8');
await writeFile(path.join(output, 'index.md'), llms, 'utf8');
await writeFile(path.join(output, 'web.config'), `<?xml version="1.0" encoding="UTF-8"?><configuration><system.webServer><staticContent><remove fileExtension=".md" /><mimeMap fileExtension=".md" mimeType="text/markdown" /><remove fileExtension=".webm" /><mimeMap fileExtension=".webm" mimeType="video/webm" /><remove fileExtension=".mp4" /><mimeMap fileExtension=".mp4" mimeType="video/mp4" /><remove fileExtension=".vtt" /><mimeMap fileExtension=".vtt" mimeType="text/vtt" /></staticContent><httpErrors errorMode="Custom" existingResponse="Replace"><remove statusCode="404" subStatusCode="-1" /><error statusCode="404" path="404.html" responseMode="File" /></httpErrors><httpProtocol><customHeaders><remove name="Content-Security-Policy" /><add name="Content-Security-Policy" value="default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; media-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'" /><remove name="X-Content-Type-Options" /><add name="X-Content-Type-Options" value="nosniff" /><remove name="Referrer-Policy" /><add name="Referrer-Policy" value="strict-origin-when-cross-origin" /><remove name="X-Robots-Tag" /><add name="X-Robots-Tag" value="${preview ? 'noindex, nofollow' : 'index, follow'}" /></customHeaders></httpProtocol></system.webServer></configuration>`, 'utf8');
console.log(`Generated ${preview ? 'preview' : 'production'} ${locale}: ${articles.length} article(s), ${releases.length} release(s) in ${path.relative(site, output)}`);
