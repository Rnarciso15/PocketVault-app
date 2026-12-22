// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Os dados dos formulários ficam apenas em memória (nos campos do próprio formulário) e nunca são registados em logs.
const english = document.documentElement.lang.startsWith('en');
const text = (pt, en) => english ? en : pt;
const forms = document.querySelectorAll('[data-public-form]');
let tokenPromise;
let submissionToken = null;
// O servidor emite, juntamente com o token CSRF, um token de envio de uso único (idempotência e tempo mínimo medido no servidor).
async function csrfToken() {
  if (!tokenPromise) tokenPromise = fetch('/api/feedback/token', { credentials: 'same-origin', cache: 'no-store' })
    .then(async response => { if (!response.ok) throw new Error('unavailable'); const body = await response.json(); if (!body.requestToken) throw new Error('unavailable'); submissionToken = body.submissionToken || null; return body.requestToken; })
    .catch(error => { tokenPromise = null; throw error; });
  return tokenPromise;
}
const optionalNumber = value => value === '' || value == null ? null : Number(value);
// Estado de uma região viva: o texto diz o que se passa; data-state (pending/success/error) só escolhe cor e símbolo.
function setState(node, kind, message) {
  node.textContent = message;
  if (!node.dataset) return;
  if (kind && message) node.dataset.state = kind; else delete node.dataset.state;
}

for (const form of forms) {
  const button = form.querySelector('[type=submit]');
  const status = form.querySelector('.form-status');
  form.addEventListener('input', event => { event.target.removeAttribute('aria-invalid'); clearFieldError(form, event.target.name); });
  form.addEventListener('invalid', event => event.target.setAttribute('aria-invalid', 'true'), true);
  form.addEventListener('submit', async event => {
    event.preventDefault();
    const kind = form.dataset.publicForm;
    const data = new FormData(form);
    const get = name => String(data.get(name) || '').trim();
    if (button.disabled || (kind === 'feedback' ? !validateFeedback(form, get, status) : !form.reportValidity())) return;
    let body;
    if (kind === 'support') body = { name: get('name') || null, email: get('email'), subject: get('subject'), category: get('category'), message: get('message'), website: get('website'), locale: document.documentElement.lang };
    else body = {
      category: get('category') || 'experience', rating: optionalNumber(data.get('rating')), comment: get('comment'),
      usageContext: get('usageContext') || null, ratings: { usability: optionalNumber(data.get('usability')) },
      guidanceNeeded: get('guidanceNeeded') || null, improvementPriority: get('improvementPriority') || null,
      usageDuration: get('usageDuration') || null, recommendation: optionalNumber(data.get('recommendation')),
      areaEase: areaEase(data), painPoints: painPoints(data),
      submissionToken, website: get('website')
    };
    button.disabled = true;
    button.setAttribute?.('aria-busy', 'true');
    setState(status, 'pending', text('A enviar…', 'Sending…'));
    try {
      const token = await csrfToken();
      const response = await fetch(`/api/${kind}`, {
        method: 'POST', credentials: 'same-origin', cache: 'no-store', headers: { 'Content-Type': 'application/json', RequestVerificationToken: token }, body: JSON.stringify(body)
      });
      if (!response.ok) {
        if (response.status === 429) throw new Error('rate-limit');
        if (response.status === 400) {
          const error = await response.json().catch(() => ({}));
          const codes = error.errors || {};
          const tokenProblem = codes.submissionToken;
          if (tokenProblem === 'submitted-too-fast') throw new Error('too-fast');
          if (tokenProblem) { tokenPromise = null; submissionToken = null; throw new Error('token'); }
          const names = Object.keys(codes);
          for (const key of names) showFieldError(form, key, serverFieldMessage(key));
          const first = names.map(key => form.elements.namedItem(key))
            .map(element => element?.focus ? element : element?.[0]).find(element => element?.focus);
          if (first) { first.setAttribute('aria-invalid', 'true'); first.focus(); }
          throw new Error('validation');
        }
        if (response.status === 403) { tokenPromise = null; submissionToken = null; throw new Error('session'); }
        if (response.status === 503) {
          const error = await response.json().catch(() => ({}));
          if (error.title === 'feedback-forwarding-unavailable') throw new Error('forwarding');
        }
        throw new Error('unavailable');
      }
      const result = await response.json();
      const panel = document.querySelector('.submission-result');
      panel.querySelector('[data-result-reference]').textContent = text('Referência: ', 'Reference: ') + result.id;
      const delivery = panel.querySelector('[data-result-delivery]');
      if (delivery) delivery.textContent = deliveryMessage(result, kind);
      // O token de envio é de uso único: um novo envio pede outro.
      tokenPromise = null; submissionToken = null;
      form.reset(); setState(status, null, ''); form.hidden = true; panel.hidden = false; panel.focus();
    } catch (error) {
      const messages = {
        'rate-limit': text('Recebemos demasiados pedidos. Aguarda um pouco antes de voltar a tentar.', 'Too many requests. Please wait before trying again.'),
        validation: text('Revê os campos assinalados e tenta novamente.', 'Check the highlighted fields and try again.'),
        'too-fast': text('Foi muito rápido. Aguarda um instante e volta a carregar em Enviar.', 'That was very fast. Wait a moment and press Send again.'),
        token: text('A página esteve aberta durante muito tempo. Carrega em Enviar outra vez.', 'This page has been open for a long time. Press Send again.'),
        forwarding: text('Guardámos o teu feedback, mas ainda não conseguimos entregá-lo à equipa. Não é um envio concluído: tenta novamente daqui a pouco (o reenvio não cria duplicados).', 'We saved your feedback but could not hand it over to the team yet. This is not a completed submission: please try again shortly (retrying does not create duplicates).'),
        session: text('A proteção do formulário expirou. Tenta enviar novamente.', 'Form security expired. Please try sending again.'),
        unavailable: text('Não foi possível confirmar o envio. Mantivemos o texto nesta página. Antes de repetir, tem em conta que o pedido pode ter chegado ao servidor.', 'We could not confirm submission. Your text remains on this page. Before retrying, please note that the request may have reached the server.')
      };
      setState(status, 'error', messages[error.message] || messages.unavailable);
      status.focus();
    } finally { button.disabled = false; button.removeAttribute?.('aria-busy'); }
  });
}

const fieldMessages = {
  rating: text('Escolhe uma classificação de 1 a 5.', 'Choose a rating from 1 to 5.'),
  comment: text('Usa no máximo 4 000 caracteres.', 'Use at most 4,000 characters.'),
};
function serverFieldMessage(key) { return fieldMessages[key] || text('Revê este campo.', 'Check this field.'); }
function errorElement(form, name) { return name && form.querySelector ? form.querySelector(`[data-error-for="${name}"]`) : null; }
function showFieldError(form, name, message) {
  const element = errorElement(form, name);
  if (!element) return;
  element.textContent = message; element.hidden = false;
}
function clearFieldError(form, name) {
  const element = errorElement(form, name);
  if (element) { element.textContent = ''; element.hidden = true; }
}
// Validação no cliente: espelha o servidor, que continua a ser a autoridade.
// Facilidade por área («install:4,account:5»): só as áreas respondidas.
function areaEase(data) {
  const parts = ['install', 'account', 'import', 'extension', 'web'].map(area => [area, String(data.get('ease-' + area) || '')]).filter(([, value]) => /^[1-5]$/.test(value));
  return parts.length ? parts.map(([area, value]) => area + ':' + value).join(',') : null;
}
// «Nada» não se mistura com outras escolhas.
function painPoints(data) {
  const values = data.getAll('painPoints').map(String);
  if (values.length === 0) return null;
  return values.includes('none') ? 'none' : values.join(',');
}
function validateFeedback(form, get, status) {
  const problems = [];
  if (!/^[1-5]$/.test(get('rating'))) problems.push('rating');
  if (get('comment').length > 4000) problems.push('comment');
  for (const name of Object.keys(fieldMessages)) clearFieldError(form, name);
  for (const name of problems) showFieldError(form, name, fieldMessages[name]);
  if (problems.length === 0) return true;
  const first = form.querySelector(`[name="${problems[0]}"]`);
  if (first && first.focus) first.focus();
  setState(status, 'error', text('Revê os campos assinalados.', 'Check the highlighted fields.'));
  return false;
}
function deliveryMessage(result, kind) {
  if (kind === 'support') return result.confirmationQueued
    ? text('A confirmação por email está em fila.', 'Your confirmation email is queued.')
    : text('O pedido foi recebido. Guarda a referência para acompanhar o pedido.', 'We received your request. Keep the reference for follow-up.');
  if (result.duplicate) return text('Já tínhamos recebido este envio: não foi criada uma segunda cópia.', 'We had already received this submission: no second copy was created.');
  return result.delivery === 'queued'
    ? text('O teu feedback foi guardado e está na fila para ser entregue por email à equipa de suporte (pode demorar alguns minutos).', 'Your feedback was saved and is queued to be delivered by email to the support team (this may take a few minutes).')
    : text('O teu feedback foi guardado e a equipa vai lê-lo no painel de administração.', 'Your feedback was saved and the team will read it in the administration panel.');
}

// Convite por email: a ligação traz a recusa no fragmento (#recusar=...), que não vai para o servidor nem para o Referer.
// Só um clique explícito, com CSRF, regista a recusa.
const declineMatch = /^#recusar=([0-9a-f]{64})$/.exec(typeof location === 'object' ? location.hash : '');
const declinePanel = document.querySelector('[data-decline]');
if (declineMatch && declinePanel) {
  declinePanel.hidden = false;
  const declineStatus = declinePanel.querySelector('.form-status');
  const confirmDecline = declinePanel.querySelector('[data-decline-confirm]');
  confirmDecline.addEventListener('click', async () => {
    confirmDecline.disabled = true;
    try {
      const token = await csrfToken();
      const response = await fetch('/api/feedback/invitation/decline', {
        method: 'POST', credentials: 'same-origin', cache: 'no-store', headers: { 'Content-Type': 'application/json', RequestVerificationToken: token },
        body: JSON.stringify({ token: declineMatch[1] })
      });
      if (!response.ok) throw new Error('unavailable');
      setState(declineStatus, 'success', text('Recusa registada. Não voltamos a enviar-te este convite.', 'Decline recorded. We will not send you this invitation again.'));
      // Remove o fragmento (e o token) do endereço visível.
      location.hash = '';
    } catch {
      setState(declineStatus, 'error', text('Não foi possível registar a recusa agora. Tenta novamente mais tarde.', 'We could not record the decline right now. Please try again later.'));
      confirmDecline.disabled = false;
    }
    declineStatus.focus();
  });
}

// Um pacote estático pode ser publicado antes da API: não convidar ao envio sem serviço.
if (forms.length) csrfToken().catch(() => {
  for (const form of forms) {
    form.hidden = true;
    const notice = document.createElement('p');
    notice.className = 'public-notice';
    notice.setAttribute('role', 'status');
    notice.textContent = text('O envio está temporariamente indisponível neste alojamento. Volta mais tarde.', 'Submissions are temporarily unavailable on this host. Please come back later.');
    form.before(notice);
  }
});
