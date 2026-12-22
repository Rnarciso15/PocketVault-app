// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Formulário de feedback simples (ADR-0098): estrutura acessível e comportamento do cliente com dados sintéticos.
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '..');
const source = fs.readFileSync(path.join(root, 'public-forms.js'), 'utf8');

for (const file of ['feedback/index.html', 'en/feedback/index.html']) {
  test(`${file}: nove perguntas de escolha e um comentário opcional para avaliação interna`, () => {
    const html = fs.readFileSync(path.join(root, file), 'utf8');
    const form = html.match(/<form[^>]*data-public-form="feedback"[\s\S]*?<\/form>/)[0];
    assert.equal((form.match(/<fieldset /g) || []).length, 9);
    for (const name of ['usageDuration', 'recommendation', 'painPoints', 'ease-install', 'ease-account', 'ease-import', 'ease-extension', 'ease-web'])
      assert.match(form, new RegExp('name="' + name + '"'), name);
    assert.equal((form.match(/name="recommendation"/g) || []).length, 11);
    assert.equal((form.match(/<textarea /g) || []).length, 1);
    assert.match(form, /<textarea id="comment" name="comment" maxlength="4000"/);
    assert.doesNotMatch(form, /<textarea[^>]*required|name="email"|name="consentToPublish|data-step/);
    assert.ok(form.indexOf('name="comment"') > form.lastIndexOf('</fieldset>'));
    assert.equal((form.match(/<input[^>]*required/g) || []).length, 5);
    assert.doesNotMatch(html, /retirar-autorizacao|withdraw-consent/);
  });
}

function harness({ responses, fields }) {
  const requests = [];
  const errors = {};
  const focused = [];
  const status = { textContent: '', focus() { focused.push('status'); } };
  const button = { disabled: false };
  const handlers = {};
  const errorFor = name => errors[name] ??= { textContent: '', hidden: true };
  const values = new Map(Object.entries(fields));
  const form = {
    dataset: { publicForm: 'feedback' }, hidden: false, values,
    querySelector: selector => {
      if (selector === '[type=submit]') return button;
      if (selector === '.form-status') return status;
      const error = /^\[data-error-for="(\w+)"\]$/.exec(selector);
      if (error) return errorFor(error[1]);
      const named = /^\[name="(\w+)"\]$/.exec(selector);
      if (named) return { focus() { focused.push(named[1]); }, setAttribute() {} };
      return null;
    },
    querySelectorAll: () => [],
    addEventListener: (type, handler) => { handlers[type] = handler; },
    reportValidity: () => true, reset() { values.clear(); },
    elements: { namedItem: () => ({ focus() {}, setAttribute() {} }) }
  };
  const panel = {
    hidden: true, focus() {},
    querySelector: selector => selector === '[data-result-reference]' ? panel.reference : selector === '[data-result-delivery]' ? panel.delivery : { hidden: true },
    reference: { textContent: '' }, delivery: { textContent: '' }
  };
  const queue = [...responses];
  vm.runInNewContext(source, {
    fetch: async (url, options) => {
      requests.push({ url, options });
      const next = url === '/api/feedback/token'
        ? { ok: true, status: 200, json: async () => ({ requestToken: 'synthetic-csrf', submissionToken: 'synthetic-submission' }) }
        : queue.shift();
      return next;
    },
    FormData: class { constructor(source) { this.values = source.values; } get(name) { const v = this.values.get(name); return Array.isArray(v) ? v[0] ?? null : v ?? null; } getAll(name) { const v = this.values.get(name); return v == null ? [] : Array.isArray(v) ? v : [v]; } has(name) { return this.values.has(name); } },
    document: {
      documentElement: { lang: 'pt-PT' },
      querySelectorAll: selector => selector === '[data-public-form]' ? [form] : [],
      querySelector: selector => selector === '.submission-result' ? panel : null,
      createElement: () => ({ setAttribute() {} })
    },
    navigator: {}
  });
  return { form, handlers, requests, errors, panel, status, focused, submit: async () => { await new Promise(setImmediate); await handlers.submit({ preventDefault() {} }); } };
}

const valid = { category: 'experience', rating: '4', usageContext: 'desktop', usability: '5', guidanceNeeded: 'installation', improvementPriority: 'performance', usageDuration: 'week', recommendation: '9', 'ease-install': '4', 'ease-import': '2', painPoints: ['sync', 'speed'], comment: '', website: '' };

test('envio válido inclui o token de envio, as respostas novas e nenhum destinatário ou remetente', async () => {
  const h = harness({ fields: valid, responses: [{ ok: true, status: 200, json: async () => ({ id: 'synthetic-id', delivery: 'queued', duplicate: false }) }] });
  await h.submit();
  const post = h.requests.find(r => r.url === '/api/feedback');
  assert.ok(post, 'o POST foi feito');
  const body = JSON.parse(post.options.body);
  assert.equal(body.rating, 4);
  assert.equal(body.usageContext, 'desktop');
  assert.equal(body.ratings.usability, 5);
  assert.equal(body.guidanceNeeded, 'installation');
  assert.equal(body.improvementPriority, 'performance');
  assert.equal(body.comment, '');
  assert.equal(body.submissionToken, 'synthetic-submission');
  assert.equal(Object.hasOwn(body, 'email'), false);
  assert.equal(Object.hasOwn(body, 'consentToPublish'), false);
  for (const forbidden of ['to', 'from', 'recipient', 'replyTo', 'cc', 'bcc', 'subject']) assert.equal(Object.hasOwn(body, forbidden), false);
  assert.equal(post.options.headers.RequestVerificationToken, 'synthetic-csrf');
  assert.match(h.panel.delivery.textContent, /fila para ser entregue/);
  assert.equal(h.form.hidden, true);
});

test('sem classificação não há pedido e o erro aparece junto do campo', async () => {
  const h = harness({ fields: { ...valid, rating: '', twoFactor: '', language: '' }, responses: [] });
  await h.submit();
  assert.equal(h.requests.filter(r => r.url === '/api/feedback').length, 0);
  assert.equal(h.errors.rating.hidden, false);
  assert.equal(h.errors.twoFactor?.hidden ?? true, true, 'as escolhas são opcionais');
  assert.match(h.errors.rating.textContent, /1 a 5/);
  assert.equal(h.focused[0], 'rating');
});

test('limite do comentário é verificado no cliente', async () => {
  const h = harness({ fields: { ...valid, comment: 'y'.repeat(4001) }, responses: [] });
  await h.submit();
  assert.equal(h.requests.filter(r => r.url === '/api/feedback').length, 0);
  assert.equal(h.errors.comment.hidden, false);
});

test('falha de encaminhamento nunca é apresentada como sucesso', async () => {
  const h = harness({ fields: valid, responses: [{ ok: false, status: 503, json: async () => ({ title: 'feedback-forwarding-unavailable' }) }] });
  await h.submit();
  assert.equal(h.form.hidden, false, 'o formulário mantém-se com o texto');
  assert.equal(h.panel.hidden, true, 'o painel de sucesso não aparece');
  assert.match(h.status.textContent, /Não é um envio concluído/);
});

test('envio demasiado rápido mostra mensagem própria e mantém os dados', async () => {
  const h = harness({ fields: valid, responses: [{ ok: false, status: 400, json: async () => ({ errors: { submissionToken: 'submitted-too-fast' } }) }] });
  await h.submit();
  assert.match(h.status.textContent, /muito rápido/);
  assert.equal(h.panel.hidden, true);
});

test('envio repetido (duplicado) diz a verdade: nenhuma segunda cópia', async () => {
  const h = harness({ fields: valid, responses: [{ ok: true, status: 200, json: async () => ({ id: 'synthetic-id', delivery: 'queued', duplicate: true }) }] });
  await h.submit();
  assert.match(h.panel.delivery.textContent, /não foi criada uma segunda cópia/);
});

test('a recusa do convite só acontece com clique explícito, por POST com CSRF, e lê o token do fragmento', async () => {
  const requests = [];
  let click;
  const declineStatus = { textContent: '', focus() {} };
  const panelNode = {
    hidden: true,
    querySelector: selector => selector === '.form-status' ? declineStatus : { addEventListener: (_t, handler) => { click = handler; }, disabled: false }
  };
  const token = 'ab'.repeat(32);
  vm.runInNewContext(source, {
    fetch: async (url, options) => { requests.push({ url, options }); return { ok: true, status: 200, json: async () => ({ requestToken: 'synthetic-csrf', declined: true }) }; },
    location: { hash: `#recusar=${token}`, pathname: '/feedback/', search: '' },
    document: {
      documentElement: { lang: 'pt-PT' },
      querySelectorAll: () => [],
      querySelector: selector => selector === '[data-decline]' ? panelNode : null
    }
  });
  assert.equal(panelNode.hidden, false);
  assert.equal(requests.length, 0, 'abrir a página não regista nada');
  await click();
  const post = requests.find(r => r.url === '/api/feedback/invitation/decline');
  assert.ok(post);
  assert.equal(JSON.parse(post.options.body).token, token);
  assert.equal(post.options.headers.RequestVerificationToken, 'synthetic-csrf');
  assert.match(declineStatus.textContent, /Recusa registada/);
});
