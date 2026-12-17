// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const source = fs.readFileSync(path.join(__dirname, '../public-forms.js'), 'utf8');

for (const available of [false, true]) {
  test(`preflight ${available ? 'disponível mantém formulário' : 'indisponível esconde formulário com aviso'} sem enviar conteúdo`, async () => {
    const notices = [], requests = [];
    const form = {
      dataset: { publicForm: 'feedback' }, hidden: false,
      querySelector: () => ({}), addEventListener() {}, before: node => notices.push(node)
    };
    vm.runInNewContext(source, {
      fetch: async (url, options) => {
        requests.push({ url, options });
        return { ok: available, json: async () => ({ requestToken: 'synthetic-test-token' }) };
      },
      document: {
        documentElement: { lang: 'pt-PT' },
        querySelectorAll: selector => selector === '[data-public-form]' ? [form] : [],
        querySelector: () => null,
        createElement: () => ({ setAttribute() {} })
      }
    });
    await new Promise(setImmediate);
    assert.equal(requests.length, 1);
    assert.equal(requests[0].url, '/api/feedback/token');
    assert.equal(requests[0].options.body, undefined);
    assert.equal(requests[0].options.method, undefined);
    assert.equal(form.hidden, !available);
    assert.equal(notices.length, available ? 0 : 1);
    if (!available) assert.match(notices[0].textContent, /temporariamente indisponível/);
  });
}
