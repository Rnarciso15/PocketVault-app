// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

// Disciplina de movimento do site (S7, docs/ux/principios-ux-animacao-2026-11-13.md): um só bloco de movimento,
// tokens em vez de durações e curvas literais, animações só com movimento permitido.
const css = fs.readFileSync(path.join(__dirname, '..', 'styles.css'), 'utf8').replace(/\r\n/g, '\n');
const tokensCss = fs.readFileSync(path.join(__dirname, '..', '..', 'design-system', 'generated', 'tokens.css'), 'utf8');

const strip = text => text.replace(/\/\*[\s\S]*?\*\//g, '');

// Devolve o corpo (entre chavetas) de cada @media cuja condição contém `needle`.
function mediaBlocks(text, needle) {
  const blocks = [];
  const clean = strip(text);
  let from = 0;
  for (;;) {
    const at = clean.indexOf('@media', from);
    if (at < 0) return blocks;
    const open = clean.indexOf('{', at);
    const condition = clean.slice(at, open);
    let depth = 1;
    let i = open + 1;
    while (depth > 0 && i < clean.length) {
      if (clean[i] === '{') depth++;
      else if (clean[i] === '}') depth--;
      i++;
    }
    if (condition.includes(needle)) blocks.push({ start: at, end: i, body: clean.slice(open + 1, i - 1) });
    from = i;
  }
}

const noPreference = mediaBlocks(css, 'prefers-reduced-motion: no-preference');
const reduce = mediaBlocks(css, 'prefers-reduced-motion: reduce');
const outsideBlocks = (() => {
  const clean = strip(css);
  const spans = [...noPreference, ...reduce].sort((a, b) => a.start - b.start);
  let out = '';
  let cursor = 0;
  for (const span of spans) { out += clean.slice(cursor, span.start); cursor = span.end; }
  return out + clean.slice(cursor);
})();

function declarations(text) {
  const result = [];
  for (const rule of text.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    for (const declaration of rule[2].split(';')) {
      const index = declaration.indexOf(':');
      if (index > 0) result.push({ selector: rule[1].trim(), property: declaration.slice(0, index).trim(), value: declaration.slice(index + 1).trim() });
    }
  }
  return result;
}

test('há um único bloco de movimento permitido e as suas regras não se repetem', () => {
  assert.equal(noPreference.length, 1, `esperado 1 bloco prefers-reduced-motion: no-preference, há ${noPreference.length}`);
  const selectors = [...noPreference[0].body.matchAll(/([^{}@]+)\{[^{}]*\}/g)].map(m => m[1].trim().replace(/\s+/g, ' ')).filter(s => !/^(from|to)$/.test(s));
  const repeated = selectors.filter((selector, index) => selectors.indexOf(selector) !== index);
  assert.deepEqual(repeated, [], 'seletores repetidos no bloco de movimento');
});

test('sem durações nem curvas literais fora de :root e do bloco de movimento reduzido', () => {
  const root = /:root\s*\{[^}]*\}/.exec(strip(css))[0];
  const body = strip(css).replace(root, '');
  const motion = declarations(body.replace(reduce[0]?.body ?? '', '')).filter(d => /^(transition|animation)(-|$)/.test(d.property));
  assert.ok(motion.length > 10, 'as declarações de movimento deviam ser detetadas');
  const literal = motion.filter(d => /(^|[\s,(])\.?\d+(\.\d+)?m?s\b|\bease(-in|-out|-in-out)?\b|cubic-bezier|\blinear\b/.test(d.value.replace(/var\([^)]*\)/g, '')));
  assert.deepEqual(literal.map(d => `${d.selector} { ${d.property}: ${d.value} }`), []);
});

test('o :root espelha exatamente os tokens de movimento usados pelo site', () => {
  const root = /:root\s*\{([^}]*)\}/.exec(strip(css))[1];
  const declared = Object.fromEntries([...root.matchAll(/(--pv-motion-[a-z-]+)\s*:\s*([^;]+);/g)].map(m => [m[1], m[2].trim()]));
  const wanted = ['duration-press', 'duration-exit', 'duration-fast', 'duration-base', 'easing-standard', 'easing-enter', 'easing-exit', 'scale-press', 'stagger-step', 'stagger-max', 'distance-lift'];
  for (const name of wanted) {
    const token = `--pv-motion-${name}`;
    const official = new RegExp(`${token}:\\s*([^;]+);`).exec(tokensCss);
    assert.ok(official, `${token} deixou de existir no Design System`);
    assert.equal(declared[token], official[1].trim(), token);
  }
  const used = new Set([...strip(css).matchAll(/var\((--pv-motion-[a-z-]+)/g)].map(m => m[1]));
  for (const token of used) assert.ok(token in declared, `${token} é usado mas não declarado no :root`);
});

test('as animações só existem com movimento permitido; @keyframes ficam no mesmo bloco', () => {
  const animated = declarations(outsideBlocks).filter(d => /^animation(-(name|duration|delay))?$/.test(d.property) && !/^none$/.test(d.value));
  assert.deepEqual(animated.map(d => `${d.selector} { ${d.property}: ${d.value} }`), []);
  assert.doesNotMatch(outsideBlocks, /@keyframes/);
  assert.match(noPreference[0].body, /@keyframes/);
});

test('movimento reduzido: tempos de .01ms, sem animação repetida e sem deslocamento suave', () => {
  assert.equal(reduce.length, 1);
  assert.match(reduce[0].body, /animation-duration:\s*\.01ms\s*!important/);
  assert.match(reduce[0].body, /transition-duration:\s*\.01ms\s*!important/);
  assert.match(reduce[0].body, /animation-iteration-count:\s*1\s*!important/);
  assert.match(reduce[0].body, /scroll-behavior:\s*auto/);
});

test('squash: escala de pressão do token (0,98) só em botões; entra em 80 ms e volta em 160 ms com a curva enter', () => {
  const block = noPreference[0].body;
  const pressed = /\.button:active[^{]*\{([^}]*)\}/.exec(block);
  assert.ok(pressed, '.button:active em falta no bloco de movimento');
  assert.match(pressed[1], /scale\(var\(--pv-motion-scale-press\)\)/);
  assert.match(pressed[1], /transition-duration:\s*var\(--pv-motion-duration-press\)/);
  const base = declarations(outsideBlocks).find(d => d.selector === '.button' && d.property === 'transition');
  assert.match(base.value, /transform var\(--pv-motion-duration-fast\) var\(--pv-motion-easing-enter\)/);
  assert.doesNotMatch(block, /scale\(\s*\.?0?\.9[0-7]/);
  assert.doesNotMatch(block, /\.plan[^{]*:active/);
});

test('a abertura da resposta do FAQ só é animada com movimento permitido', () => {
  assert.match(noPreference[0].body, /\.faq-list details\[open\] > p \{ animation: content-enter var\(--pv-motion-duration-base\)/);
  assert.deepEqual(declarations(outsideBlocks).filter(d => d.property === 'animation-delay'), []);
});
