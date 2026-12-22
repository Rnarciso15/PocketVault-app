// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// Decisões de movimento de 2026-12-19 na landing: cabeçalho com desfoque ao descer, botão Descarregar e capturas reveladas uma vez.
const root = path.join(__dirname, '..');
const read = (...parts) => fs.readFileSync(path.join(root, ...parts), 'utf8').replace(/\r\n/g, '\n');
const css = read('styles.css');
const script = read('scroll-reveal.js');
const html = read('index.html');
const reduce = css.slice(css.lastIndexOf('@media (prefers-reduced-motion: reduce)'));

test('cabeçalho: o desfoque só aparece ao descer, com fallback sólido e transição do token rápido (160 ms)', () => {
  assert.match(css, /@supports \(\(backdrop-filter: blur\(1px\)\) or \(-webkit-backdrop-filter: blur\(1px\)\)\) \{/);
  assert.match(css, /\.site-header\.is-scrolled:not\(\.menu-open\) \{ background: rgb\(40 42 47 \/ \.78\); -webkit-backdrop-filter: blur\(14px\); backdrop-filter: blur\(14px\); \}/);
  assert.match(css, /transition: background-color var\(--pv-motion-duration-fast\)[^;]*backdrop-filter var\(--pv-motion-duration-fast\)/);
  assert.match(css, /\.site-header\.is-scrolled \{ border-color: rgb\(255 255 255 \/ \.24\); background: #282a2f; \}/, 'sem backdrop-filter fica o fundo sólido');
  assert.match(read('navigation.js'), /classList\.toggle\('is-scrolled', window\.scrollY > 20\)/);
});

test('botão Descarregar: a seta decorativa (CSS) avança 3 px e a cor realça; a seta não avança com movimento reduzido', () => {
  assert.match(css, /\.site-header nav \.nav-beta::after \{ content: "→"; content: "→" \/ ""; display: inline-block; \}/);
  const movement = /@media \(prefers-reduced-motion: no-preference\) \{([\s\S]*?)\n\}\n/.exec(css)?.[1] ?? '';
  assert.match(movement, /\.nav-beta:hover::after, \.site-header nav \.nav-beta:focus-visible::after \{ transform: translateX\(3px\); \}/);
  assert.match(movement, /\.download-button:hover img[^}]*filter: brightness\(1\.12\)/);
  assert.doesNotMatch(css.replace(movement, ''), /translateX\(3px\)/, 'o avanço só existe com movimento permitido');
  assert.match(css, /\.site-header nav \.nav-beta:hover \{ color: #fff; background: var\(--button-hover\); \}/);
  assert.match(html, /<a class="nav-beta" href="#lancamento">Descarregar para Windows<\/a>/, 'o texto e a ligação não mudam; a seta não é texto');
  assert.match(reduce, /animation-duration: \.01ms !important/);
});

test('capturas e vídeos do produto: sobem e aparecem uma vez (scroll-reveal), sem contadores animados', () => {
  assert.match(script, /\[data-product-showcase\], figure\.help-video, \.article-body figure, \.article-body img, \[data-reveal-media\]/);
  assert.match(script, /getBoundingClientRect\(\)\.top > window\.innerHeight/, 'só o que começa abaixo da dobra');
  assert.match(script, /observer\.unobserve\(entry\.target\)/, 'uma só vez');
  assert.match(script, /prefers-reduced-motion: reduce\)'\)\.matches\) return/, 'movimento reduzido: nada fica escondido');
  assert.doesNotMatch(script, /\.style\b|requestAnimationFrame|countUp|counter/i);
  assert.match(html, /data-product-showcase/);
  assert.doesNotMatch(html, /<video[^>]*\bautoplay\b/);
});
