// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// Revelar ao fazer scroll, uma só vez: melhoria progressiva, só com movimento permitido, nunca no hero nem em artigos/páginas legais.
const root = path.join(__dirname, '..');
const read = (...parts) => fs.readFileSync(path.join(root, ...parts), 'utf8').replace(/\r\n/g, '\n');
const script = read('scroll-reveal.js');
const css = read('styles.css');
const helpCss = fs.readFileSync(path.join(root, '..', 'docs', 'help-portal', 'site', 'src', 'styles.css'), 'utf8');
const helpBuild = fs.readFileSync(path.join(root, '..', 'docs', 'help-portal', 'site', 'scripts', 'build.mjs'), 'utf8');

test('o estado escondido só existe em no-preference e o conteúdo é visível por defeito', () => {
  const block = /@media \(prefers-reduced-motion: no-preference\) \{([\s\S]*?)\n\}\n/.exec(css)?.[1] ?? '';
  assert.match(block, /\[data-reveal="pending"\] \{ opacity: 0; transform: translateY\(16px\); \}/);
  assert.match(block, /\[data-reveal="shown"\] \{ transition: opacity var\(--pv-motion-duration-base\) var\(--pv-motion-easing-enter\)/);
  assert.doesNotMatch(css.replace(block, ''), /data-reveal/, 'nada de data-reveal fora do bloco de movimento permitido');
  assert.match(helpCss, /@media\(prefers-reduced-motion:no-preference\)\{\[data-reveal="pending"\]\{opacity:0;transform:translateY\(16px\)\}/);
  assert.doesNotMatch(helpCss.replace(/@media\(prefers-reduced-motion:no-preference\)\{\[data-reveal[^\n]*/, ''), /data-reveal/);
});

test('o script observa uma vez, faz unobserve, respeita movimento reduzido e não esconde o hero', () => {
  assert.match(script, /prefers-reduced-motion: reduce/);
  assert.match(script, /'IntersectionObserver' in window/);
  assert.match(script, /observer\.unobserve\(entry\.target\)/);
  assert.match(script, /:not\(\.hero\)/);
  assert.match(script, /getBoundingClientRect\(\)\.top > window\.innerHeight/, 'só secções abaixo da dobra');
  assert.match(script, /setAttribute\('data-reveal', 'pending'\)/);
  assert.doesNotMatch(script, /\.style\b|setAttribute\(\s*['"]style|innerHTML|eval\(|scroll'|addEventListener\('scroll/, 'sem estilos inline, sem listeners de scroll (sem parallax)');
});

test('a landing e a Ajuda carregam o mesmo ficheiro; páginas legais e artigos não revelam', () => {
  assert.match(read('main.js'), /import '\.\/scroll-reveal\.js';/);
  assert.match(helpBuild, /marketing\/scroll-reveal\.js/);
  assert.match(helpBuild, /assets\/scroll-reveal\.js" defer/);
  assert.match(script, /'main > section:/, 'só secções diretas de <main>');
  const legalEntry = read('public-pages.js');
  assert.doesNotMatch(legalEntry, /scroll-reveal/, 'as páginas legais e públicas não carregam o revelar');
  assert.doesNotMatch(helpBuild, /<article[^`]*data-reveal/);
});
