// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const requestedLocale = location.pathname.startsWith('/en/') ? 'en' : 'pt-PT';
if (document.documentElement.lang !== requestedLocale) {
  fetch(`/${requestedLocale}/404.html`, { credentials: 'same-origin' })
    .then(response => response.ok ? response.text() : Promise.reject())
    .then(html => {
      const translated = new DOMParser().parseFromString(html, 'text/html');
      document.documentElement.replaceWith(translated.documentElement);
      const script = document.createElement('script');
      script.src = `/${requestedLocale}/assets/main.js`;
      document.head.append(script);
    })
    .catch(() => {});
}
