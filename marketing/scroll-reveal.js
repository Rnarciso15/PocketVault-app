// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Revelar ao fazer scroll, uma só vez: as secções que começam abaixo da dobra sobem 16 px com fade ao entrar no ecrã.
// Melhoria progressiva: sem JavaScript, sem IntersectionObserver ou com movimento reduzido nada fica escondido; o estado
// «pending» só é aplicado aqui (e o CSS só o esconde com movimento permitido). O hero e tudo o que já está à vista
// ficam intactos, por isso não há deslocamento de layout (só opacity/transform). Sem parallax; cada secção é observada
// uma vez e deixa de ser observada logo que é revelada. Usado pela landing (módulo) e pelo Centro de Ajuda (script clássico).
(() => {
  if (typeof window === 'undefined' || !('IntersectionObserver' in window) || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  // Secções diretas de <main> (sem o hero) e, à parte, as capturas e os vídeos do produto; páginas legais e o texto dos artigos ficam de fora. data-no-reveal exclui à mão.
  const sections = [...document.querySelectorAll('main > section:not(.hero):not([data-no-reveal]):not([hidden])')];
  // Capturas e vídeos do produto (a galeria da landing e as figuras dos artigos do Centro de Ajuda) também sobem e aparecem uma só vez,
  // desde que comecem abaixo da dobra e não estejam já dentro de uma secção revelada.
  const media = [...document.querySelectorAll('[data-product-showcase], figure.help-video, .article-body figure, .article-body img, [data-reveal-media]')]
    .filter(element => !element.closest('[data-no-reveal]') && !sections.some(section => section.contains(element)) && !element.parentElement?.closest('figure, [data-product-showcase]'));
  const targets = [...sections, ...media].filter(element => element.getBoundingClientRect().top > window.innerHeight);
  if (targets.length === 0) return;
  const observer = new IntersectionObserver(entries => {
    for (const entry of entries) {
      if (!entry.isIntersecting) continue;
      entry.target.setAttribute('data-reveal', 'shown');
      observer.unobserve(entry.target);
    }
  }, { rootMargin: '0px 0px -8% 0px', threshold: 0.05 });
  for (const target of targets) {
    target.setAttribute('data-reveal', 'pending');
    observer.observe(target);
  }
})();
