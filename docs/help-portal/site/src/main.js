// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
(() => {
const locale = document.documentElement.lang === 'en' ? 'en' : 'pt-PT';
const localeRoot = `/${locale}`;
const text = locale === 'en' ? {
  results: n => n === 1 ? '1 result.' : n + ' results.', loading: 'Searching…', unavailable: 'Search is unavailable. Browse the categories instead.',
  empty: 'No results. Try different search terms.', copied: 'Link copied.', copyFailed: 'Could not copy the link in this context.',
  markdownCopied: 'Markdown copied.', markdownFailed: 'Could not copy the Markdown.'
} : {
  results: n => n === 1 ? '1 resultado.' : n + ' resultados.', loading: 'A pesquisar…', unavailable: 'Pesquisa indisponível. Usa a navegação por categorias.',
  empty: 'Sem resultados. Experimenta outros termos.', copied: 'Ligação copiada.', copyFailed: 'Não foi possível copiar a ligação neste contexto.',
  markdownCopied: 'Markdown copiado.', markdownFailed: 'Não foi possível copiar o Markdown.'
};
// Região viva persistente (está no HTML desde o carregamento): as mensagens só são anunciadas de forma fiável se a região
// já existia antes de o texto mudar. Criar um role="status" já com texto (como o aviso visual) não é anunciado por todos.
const live = document.querySelector('#live-status');
const announce = message => { if (!live) return; live.textContent = ''; setTimeout(() => { live.textContent = message; }, 50); };
// O nome do botão do menu é constante; aberto/fechado vai só em aria-expanded (mudar os dois dizia «Fechar…, expandido»).
const menu = document.querySelector('.menu-button');
document.querySelector('.search-toggle')?.addEventListener('click', () => {
  sidebar.classList.add('open'); menu.setAttribute('aria-expanded', 'true');
  document.querySelector('[data-mobile-search]')?.focus();
});
const sidebar = document.querySelector('#sidebar');
menu?.addEventListener('click', () => {
  const open = sidebar.classList.toggle('open');
  menu.setAttribute('aria-expanded', String(open));
});

let index;
// `fold` tira acentos e mai\u00fasculas; `normalize` limita s\u00f3 o que o utilizador escreve (o texto indexado n\u00e3o se corta).
const fold = value => value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase(locale);
const normalize = value => fold(value).slice(0, 100);
async function results(input) {
  const panel = input.parentElement.querySelector('.search-results');
  panel.replaceChildren();
  const query = normalize(input.value.trim());
  panel.hidden = !query;
  if (!query) return;
  panel.textContent = '';
  const loading = document.createElement('div'); loading.className = 'no-results loading'; loading.textContent = text.loading; panel.append(loading);
  index ??= fetch(`${localeRoot}/search-index.json`, { credentials: 'same-origin' })
    .then(response => { if (!response.ok) throw new Error('Search unavailable'); return response.json(); })
    .catch(() => { index = null; return null; });
  const entries = await index;
  if (query !== normalize(input.value.trim())) return;
  if (!entries) { panel.textContent = text.unavailable; announce(text.unavailable); return; }
  // Todas as palavras da pesquisa têm de aparecer (por qualquer ordem); os títulos pesam mais do que o texto e os sinónimos.
  const words = query.split(/\s+/).filter(Boolean);
  const scored = [];
  for (const item of entries) {
    const title = fold(item.title);
    const haystack = fold(`${item.title} ${item.description} ${item.category} ${item.terms}`);
    if (!words.every(word => haystack.includes(word))) continue;
    scored.push({ item, score: words.reduce((sum, word) => sum + (title.includes(word) ? 3 : 0), 0) + (title.includes(query) ? 5 : 0) });
  }
  const matches = scored.sort((a, b) => b.score - a.score).map(entry => entry.item).slice(0, 8);
  panel.replaceChildren();
  if (!matches.length) { panel.textContent = text.empty; announce(text.empty); return; }
  for (const item of matches) {
    const link = document.createElement('a');
    link.href = `${localeRoot}/${item.slug}/`;
    link.textContent = item.title;
    const detail = document.createElement('small');
    detail.textContent = item.description;
    link.append(detail);
    panel.append(link);
  }
  announce(text.results(matches.length));
}
for (const input of document.querySelectorAll('input[type=search]')) input.addEventListener('input', () => results(input));
document.addEventListener('keydown', event => {
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
    event.preventDefault();
    [...document.querySelectorAll('#search, [data-hero-search], [data-mobile-search]')].find(input => input.getClientRects().length)?.focus();
  }
  if (event.key === 'Escape') { document.querySelectorAll('.search-results').forEach(panel => { panel.hidden = true; }); sidebar?.classList.remove('open'); menu?.setAttribute('aria-expanded', 'false'); }
});

const releaseCards = [...document.querySelectorAll('[data-release-card]')];
const releaseQuery = document.querySelector('[data-release-search]');
const platformFilter = document.querySelector('[data-platform-filter]');
function filterReleases() {
  if (!releaseCards.length) return;
  const query = normalize(releaseQuery?.value.trim() ?? '');
  const platform = platformFilter?.value ?? 'all';
  let visible = 0;
  for (const card of releaseCards) {
    const text = fold(card.textContent);
    const platforms = card.dataset.platforms.split('|');
    const show = (!query || text.includes(query)) && (platform === 'all' || platforms.includes(platform));
    card.hidden = !show;
    if (show) visible++;
  }
  const empty = document.querySelector('[data-release-empty]');
  if (empty) empty.hidden = visible > 0;
  announce(visible > 0 ? text.results(visible) : text.empty);
}
releaseQuery?.addEventListener('input', filterReleases);
platformFilter?.addEventListener('change', filterReleases);

function toast(message) {
  const notice = document.createElement('div');
  // O aviso visual não é a região viva (ver announce): fica fora da árvore de acessibilidade para não duplicar a leitura.
  notice.className = 'toast'; notice.setAttribute('aria-hidden', 'true'); notice.textContent = message;
  document.body.append(notice); setTimeout(() => notice.remove(), 1800);
  announce(message);
}
// O feedback visual nunca pode transformar uma cópia bem-sucedida em erro: falha em silêncio.
function flash(button) {
  try { button.classList.add('done'); setTimeout(() => button.classList.remove('done'), 1200); } catch { /* feedback visual opcional */ }
}
// Cópia e feedback separados; o botão é guardado antes do primeiro await (currentTarget fica null depois).
async function copyWithFeedback(button, getText, okMessage, failMessage) {
  let copied = false;
  try { await navigator.clipboard.writeText(await getText()); copied = true; }
  catch { toast(failMessage); return; }
  if (copied) { flash(button); toast(okMessage); }
}
document.querySelector('[data-copy-link]')?.addEventListener('click', event => {
  const button = event.currentTarget;
  return copyWithFeedback(button, () => location.href, text.copied, text.copyFailed);
});
document.querySelector('[data-copy-markdown]')?.addEventListener('click', event => {
  const button = event.currentTarget;
  const url = button.dataset.copyMarkdown;
  return copyWithFeedback(button, async () => { const response = await fetch(url); if (!response.ok) throw new Error('markdown'); return response.text(); }, text.markdownCopied, text.markdownFailed);
});

const viewer = document.querySelector('#viewer');
const stage = viewer?.querySelector('.viewer-stage');
const level = viewer?.querySelector('[data-zoom-level]');
let zoom = 1;
let fitWidth = 0;
const viewerImage = stage?.querySelector('img');
// Largura que faz a imagem caber inteira (largura e altura) na área útil do visualizador.
function measureFit() {
  const style = getComputedStyle(stage);
  const width = stage.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
  const height = stage.clientHeight - parseFloat(style.paddingTop) - parseFloat(style.paddingBottom);
  const ratio = viewerImage.naturalWidth > 0 && viewerImage.naturalHeight > 0 ? viewerImage.naturalWidth / viewerImage.naturalHeight : width / Math.max(height, 1);
  fitWidth = Math.max(1, Math.min(width, height * ratio));
}
function setZoom(value) {
  zoom = Math.min(4, Math.max(1, Math.round(value * 4) / 4));
  viewerImage.style.setProperty('--w', `${Math.round(fitWidth * zoom)}px`);
  level.textContent = `${Math.round(zoom * 100)}%`;
  viewer.querySelector('[data-zoom-out]').disabled = zoom <= 1;
  viewer.querySelector('[data-zoom-in]').disabled = zoom >= 4;
  stage.classList.toggle('pannable', zoom > 1);
}
function fit() {
  measureFit();
  setZoom(1);
  stage.scrollTo(0, 0);
}
let opener;
function openViewer(image, origin) {
  opener = origin;
  viewer.querySelector('img').src = image.src;
  viewer.querySelector('img').alt = image.alt;
  viewer.showModal();
  if (viewerImage.complete) fit(); else viewerImage.addEventListener('load', fit, { once: true });
  viewer.querySelector('.viewer-close').focus();
}
for (const image of document.querySelectorAll('.article-body img, .diagram img')) image.addEventListener('click', () => openViewer(image, image));
// As imagens do artigo ampliam-se ao clicar; sem isto o teclado e o leitor de ecrã não chegavam ao visualizador (WCAG 2.1.1).
// Os diagramas já têm o botão «Ampliar» e ficam de fora.
for (const image of document.querySelectorAll('.article-body img:not(.diagram img)')) {
  image.tabIndex = 0; image.setAttribute('role', 'button'); image.setAttribute('aria-haspopup', 'dialog');
  image.addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); openViewer(image, image); } });
}
for (const button of document.querySelectorAll('[data-zoom]')) button.addEventListener('click', () => openViewer(button.closest('.diagram').querySelector('img'), button));
viewer?.addEventListener('close', () => opener?.focus?.());
viewer?.querySelector('.viewer-close')?.addEventListener('click', () => viewer.close());
viewer?.querySelector('[data-zoom-in]')?.addEventListener('click', () => setZoom(zoom + .5));
viewer?.querySelector('[data-zoom-out]')?.addEventListener('click', () => setZoom(zoom - .5));
viewer?.querySelector('[data-zoom-fit]')?.addEventListener('click', fit);
window.addEventListener('resize', () => { if (viewer?.open) { const ratio = zoom; measureFit(); setZoom(ratio); } });
let drag;
stage?.addEventListener('pointerdown', event => {
  if (event.pointerType !== 'mouse' || event.button !== 0 || zoom <= 1) return;
  drag = { x: event.clientX, y: event.clientY, left: stage.scrollLeft, top: stage.scrollTop };
  stage.setPointerCapture(event.pointerId);
  stage.classList.add('dragging');
});
stage?.addEventListener('pointermove', event => {
  if (!drag) return;
  stage.scrollLeft = drag.left - (event.clientX - drag.x);
  stage.scrollTop = drag.top - (event.clientY - drag.y);
});
for (const type of ['pointerup', 'pointercancel']) stage?.addEventListener(type, () => { drag = null; stage.classList.remove('dragging'); });
viewer?.addEventListener('keydown', event => {
  if (event.key === '+' || event.key === '=') setZoom(zoom + .5);
  else if (event.key === '-') setZoom(zoom - .5);
  else if (event.key === '0') setZoom(1);
});
viewer?.addEventListener('click', event => { if (event.target === viewer) viewer.close(); });

const headings = [...document.querySelectorAll('.article-body h2[id], .article-body h3[id]')];
if ('IntersectionObserver' in window && headings.length) {
  const links = [...document.querySelectorAll('.toc a')];
  const observer = new IntersectionObserver(entries => {
    for (const entry of entries) if (entry.isIntersecting) {
      links.forEach(link => link.removeAttribute('aria-current'));
      document.querySelector(`.toc a[href="#${CSS.escape(entry.target.id)}"]`)?.setAttribute('aria-current', 'location');
    }
  }, { rootMargin: '-15% 0px -75% 0px' });
  headings.forEach(heading => observer.observe(heading));
}
})();
