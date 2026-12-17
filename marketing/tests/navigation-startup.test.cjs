// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');

test('o arranque da navegação não força leitura de scroll antes do layout inicial', () => {
  const events = {};
  let scrollReads = 0;
  const states = new Set();
  const header = {
    classList: { add: x => states.add(x), remove: x => states.delete(x), toggle: (x, enabled) => enabled ? states.add(x) : states.delete(x) },
    addEventListener() {}, contains: () => false
  };
  const button = { setAttribute() {}, addEventListener() {}, getAttribute: () => 'false' };
  const navigation = { contains: () => false, addEventListener() {}, hidden: false };
  const window = {
    matchMedia: () => ({ matches: false, addEventListener() {} }),
    addEventListener: (name, handler) => { events[name] = handler; },
    get scrollY() { scrollReads++; return 100; }
  };
  vm.runInNewContext(fs.readFileSync(path.join(__dirname, '../navigation.js'), 'utf8'), {
    window,
    document: {
      querySelector: selector => ({ '.menu-toggle': button, '#site-navigation': navigation, '.site-header': header })[selector],
      documentElement: { lang: 'pt-PT' }, addEventListener() {}
    }
  });
  assert.equal(scrollReads, 0);
  assert.equal(navigation.hidden, false);
  events.pageshow();
  assert.equal(states.has('is-scrolled'), true);
  assert.equal(scrollReads, 1);
});
