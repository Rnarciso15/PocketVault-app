// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Seletor de idioma PT | EN: ao clicar, o indicador desliza (com overshoot, em CSS) para a opção escolhida e só depois
// a página navega. Sem JavaScript, ou com movimento reduzido, a ligação funciona logo, como qualquer outra.
const SETTLE_MS = 440;
// O cofre Web vive na mesma origem e lê «pv-lang» (ver Client/i18n/i18n.js): guardar aqui a escolha faz o cofre abrir no
// idioma em que o site está. O idioma da página que se está a ver é sempre a escolha mais recente.
const KEY = 'pv-lang';
const remember = value => { try { localStorage.setItem(KEY, value); } catch { /* sem armazenamento: o cofre segue o browser */ } };
const language = el => (el?.getAttribute('hreflang') ?? el?.closest('[lang]')?.getAttribute('lang') ?? '').toLowerCase().startsWith('en') ? 'en' : 'pt-PT';
remember(document.documentElement.lang.toLowerCase().startsWith('en') ? 'en' : 'pt-PT');

for (const group of document.querySelectorAll('.language-switch')) {
  const link = group.querySelector(':scope > a[href]');
  const current = group.querySelector(':scope > [aria-current="page"]');
  if (!link || !current) continue;
  const restore = () => {
    link.removeAttribute('aria-current');
    current.setAttribute('aria-current', 'page');
  };
  link.addEventListener('click', event => {
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    remember(language(link));
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    event.preventDefault();
    link.setAttribute('aria-current', 'page');
    current.removeAttribute('aria-current');
    window.setTimeout(() => { window.location.assign(link.href); }, SETTLE_MS);
  });
  // Voltar atrás (cache de páginas) mostra o estado original, não o do clique.
  window.addEventListener('pageshow', event => { if (event.persisted) restore(); });
}
