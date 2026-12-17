// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Formulário de feedback e páginas de apoio seguem o design system (redesenho de 2026-11-25): só tokens --pv-*,
// movimento pelos tokens e desligado com movimento reduzido, menos texto e passo a passo acessível.
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8').replace(/\r\n/g, '\n');
const strip = text => text.replace(/\/\*[\s\S]*?\*\//g, '');
const css = strip(read('public-pages.css'));
const tokens = read('../design-system/generated/tokens.css');

/** Declarações (propriedade, valor) de todas as regras, incluindo as dentro de @media; sem os parâmetros das @media. */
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
const withoutVars = value => value.replace(/var\([^)]*\)/g, '');

test('public-pages.css importa os tokens do design system e só usa var(--pv-*)', () => {
  assert.match(read('public-pages.css'), /^\/\*[\s\S]*?\*\/\s*@import "\.\.\/design-system\/generated\/tokens\.css";/);
  const used = [...new Set([...css.matchAll(/var\(\s*(--[a-z0-9-]+)/g)].map(match => match[1]))];
  assert.ok(used.length > 40, 'a folha devia usar muitos tokens');
  assert.deepEqual(used.filter(name => !name.startsWith('--pv-')), [], 'só tokens --pv-*');
  const defined = new Set([...tokens.matchAll(/(--pv-[a-z0-9-]+)\s*:/g)].map(match => match[1]));
  assert.deepEqual(used.filter(name => !defined.has(name)), [], 'todo o token usado existe nos tokens gerados');
});

test('public-pages.css: sem cores, espaçamentos, tamanhos, raios ou sombras literais', () => {
  assert.doesNotMatch(css, /#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(/, 'sem cores literais');
  assert.doesNotMatch(css, /box-shadow:/, 'sem sombras: a profundidade faz-se por degraus de tom');
  // Valores com unidade só dentro de tokens; exceções: o ponto de 1 px de campos escondidos (sr-only), o -10000px do honeypot e em/turn.
  const allowed = new Set(['.rating-select-native', '.star-rating input, .public-form .star-rating input', '.spam-field']);
  const offenders = declarations(css)
    .filter(item => !allowed.has(item.selector))
    .filter(item => /(?<![\w.-])-?\d*\.?\d+(px|rem|ms)\b|(?<![\w.-])\d+(\.\d+)?s\b/.test(withoutVars(item.value)))
    .map(item => `${item.selector} { ${item.property}: ${item.value} }`);
  assert.deepEqual(offenders, []);
});

test('public-pages.css: alvos de 44 px e estados hover, focus-visible, disabled e invalid existem', () => {
  assert.match(css, /\.survey-option \{[^}]*min-block-size: var\(--pv-size-target\)/);
  assert.match(css, /\.public-form :is\(input:not\(\[type=checkbox\]\):not\(\[type=radio\]\), select, textarea\) \{[^}]*min-height: var\(--pv-size-control\)/);
  for (const state of [':hover', ':focus-visible', ':disabled', '[aria-invalid=true]', '[aria-busy=true]']) assert.ok(css.includes(state), state);
  assert.match(css, /outline: var\(--pv-stroke-focus\) solid var\(--pv-color-focus-ring\)/);
});

test('public-pages.css: o movimento só existe no bloco no-preference, pelos tokens, e há bloco para movimento reduzido', () => {
  const start = css.indexOf('@media (prefers-reduced-motion: no-preference)');
  const reduceStart = css.indexOf('@media (prefers-reduced-motion: reduce)');
  assert.ok(start > 0 && reduceStart > start, 'blocos em falta');
  const motion = css.slice(start, reduceStart);
  const reduce = css.slice(reduceStart);
  assert.match(reduce, /animation: none !important/);
  assert.match(reduce, /transition: none !important/);
  for (const token of ['--pv-motion-duration-base', '--pv-motion-duration-fast', '--pv-motion-easing-enter', '--pv-motion-easing-standard', '--pv-motion-stagger-step'])
    assert.ok(motion.includes(token), `o bloco de movimento devia usar ${token}`);
  const outside = declarations(css.slice(0, start)).filter(item => /^(transition|animation)(-|$)/.test(item.property));
  assert.deepEqual(outside.map(item => `${item.selector} { ${item.property}: ${item.value} }`), [], 'movimento fora do bloco no-preference');
  const literal = declarations(motion).filter(item => /^(transition|animation)/.test(item.property) && !item.value.includes('linear infinite')
    && /(?<![\w.-])\d*\.?\d+m?s\b|\bease(-in|-out|-in-out)?\b|cubic-bezier/.test(withoutVars(item.value)));
  assert.deepEqual(literal.map(item => `${item.selector} { ${item.property}: ${item.value} }`), []);
  for (const keyframes of ['pv-rise']) assert.ok(motion.includes(`@keyframes ${keyframes}`), keyframes);
  assert.match(motion, /::details-content/);
  assert.match(motion, /interpolate-size: allow-keywords/);
});

test('o estado de envio usa data-state (pendente/sucesso/erro) e o texto continua a dizer o que se passa', () => {
  const js = read('public-forms.js');
  for (const state of ["'pending'", "'success'", "'error'"]) assert.ok(js.includes(`setState(`) && js.includes(state), state);
  assert.match(js, /aria-busy/);
  assert.doesNotMatch(js, /localStorage|sessionStorage|innerHTML/, 'as respostas ficam só nos campos, em memória');
});
