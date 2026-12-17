// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
(() => {
  const button = document.querySelector('.menu-toggle');
  const navigation = document.querySelector('#site-navigation');
  const header = document.querySelector('.site-header');
  if (!button || !navigation || !header) return;

  const compact = window.matchMedia('(max-width: 1100px)');
  // O nome do botão é constante («Menu de navegação»); aberto/fechado vai só em aria-expanded. Mudar o nome E o estado
  // fazia o leitor de ecrã dizer «Fechar menu de navegação, expandido».
  button.setAttribute('aria-label', document.documentElement.lang === 'en' ? 'Navigation menu' : 'Menu de navegação');
  const closeMenu = (restoreFocus = false) => {
    header.classList.remove('menu-open');
    button.setAttribute('aria-expanded', 'false');
    navigation.hidden = true;
    if (restoreFocus) button.focus();
  };

  const updateLayout = () => {
    header.classList.add('has-mobile-menu');
    if (compact.matches) {
      if (button.getAttribute('aria-expanded') !== 'true') {
        closeMenu(navigation.contains(document.activeElement));
      }
    } else {
      header.classList.remove('menu-open');
      navigation.hidden = false;
      button.setAttribute('aria-expanded', 'false');
    }
  };

  button.addEventListener('click', () => {
    const opening = button.getAttribute('aria-expanded') !== 'true';
    button.setAttribute('aria-expanded', String(opening));
    header.classList.toggle('menu-open', opening);
    navigation.hidden = !opening;
    if (opening) navigation.querySelector('a')?.focus();
  });

  navigation.addEventListener('click', (event) => {
    if (event.target.closest('a') && compact.matches) closeMenu();
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && button.getAttribute('aria-expanded') === 'true') closeMenu(true);
  });
  document.addEventListener('pointerdown', (event) => {
    if (compact.matches && !header.contains(event.target) && button.getAttribute('aria-expanded') === 'true') {
      closeMenu(navigation.contains(document.activeElement));
    }
  });
  header.addEventListener('focusout', (event) => {
    if (compact.matches && event.relatedTarget && !header.contains(event.relatedTarget)) closeMenu();
  });
  compact.addEventListener('change', updateLayout);
  const updateScrolledState = () => header.classList.toggle('is-scrolled', window.scrollY > 20);
  window.addEventListener('scroll', updateScrolledState, { passive: true });
  window.addEventListener('pageshow', updateScrolledState);
  updateLayout();
})();
