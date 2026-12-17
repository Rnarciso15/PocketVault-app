// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { hasPermission, hasRecentMfa } from './api.js';

// Painel de indicadores agregados (ADR-0096). O browser só apresenta números já calculados pelo servidor: não soma,
// não converte moeda e não deduz contas, dispositivos ou pessoas. Texto sempre via textContent.
const labels = {
  pt: {
    loading: 'A carregar indicadores…', failed: 'Não foi possível carregar os indicadores. Tenta novamente.',
    unavailable: 'Os indicadores ainda não estão disponíveis.', noRead: 'Esta conta não tem permissão para consultar indicadores.',
    mfa: 'Confirma novamente o MFA para exportar.', retry: 'Tentar novamente',
    intro: 'Valores agregados calculados no servidor a partir das tabelas de contas, ativações, armazenamento e feedback. Sem conteúdo de cofres e sem identificação de pessoas.',
    days: 'Período', d7: 'Últimos 7 dias', d30: 'Últimos 30 dias', d90: 'Últimos 90 dias', apply: 'Atualizar', export: 'Exportar CSV',
    generated: 'Calculado em (UTC)', accounts: 'Contas', desktop: 'Ativações Desktop', sync: 'Atividade de sincronização', storage: 'Armazenamento Cloud', feedback: 'Feedback',
    active: 'Contas ativas', verified: 'Contas com email verificado', unverified: 'Contas por verificar', createdInPeriod: 'Contas criadas no período', ceiling: 'Teto de contas do beta',
    activeActivations: 'Ativações Desktop em vigor', accountsWithActivation: 'Contas com Desktop ativado', activatedInPeriod: 'Ativações no período', activeSyncClients: 'Clientes de sincronização registados',
    vaultsWithEncryptedData: 'Cofres com dados cifrados', vaultsWrittenInPeriod: 'Cofres com escrita no período', recordsChangedInPeriod: 'Registos alterados no período',
    usedBytes: 'Armazenamento usado', ceilingBytes: 'Teto de armazenamento', usedPercent: 'Utilização do teto',
    submissions: 'Submissões de feedback', evaluations: 'Avaliações recebidas', averageRating: 'Média global', recommendation: 'Recomendação (NPS)', supportOpen: 'Suporte por resolver',
    categories: 'Feedback por categoria', category: 'Categoria', count: 'Submissões', none: 'Ainda não existem submissões neste período.',
    feedbackUnavailable: 'O módulo de feedback não está disponível; os restantes indicadores continuam válidos.',
    problem: 'Problema', suggestion: 'Sugestão', experience: 'Experiência geral', notices: 'Como ler estes números', responses: 'respostas válidas',
    'submissions-are-not-unique-participants': 'As submissões de feedback não são participantes únicos: a mesma pessoa pode submeter várias vezes e não há identificação.',
    'voluntary-samples-do-not-represent-the-market': 'As amostras são voluntárias e não representam o mercado nem todos os utilizadores. O NPS só aparece com pelo menos 10 respostas.',
    'desktop-installations-without-account-are-not-visible': 'As instalações Desktop sem conta ou sem ativação não aparecem: o servidor só vê o que se ligou a ele.',
    'sync-activity-cannot-distinguish-desktop-from-web': 'A escrita cifrada não distingue o Desktop da Web. Mostra cofres com atividade, não pessoas.'
  },
  en: {
    loading: 'Loading indicators…', failed: 'Could not load the indicators. Please try again.',
    unavailable: 'The indicators are not available yet.', noRead: 'This account cannot read indicators.',
    mfa: 'Confirm MFA again before exporting.', retry: 'Try again',
    intro: 'Aggregated values computed on the server from the accounts, activations, storage and feedback tables. No vault content and no identification of people.',
    days: 'Period', d7: 'Last 7 days', d30: 'Last 30 days', d90: 'Last 90 days', apply: 'Refresh', export: 'Export CSV',
    generated: 'Computed at (UTC)', accounts: 'Accounts', desktop: 'Desktop activations', sync: 'Sync activity', storage: 'Cloud storage', feedback: 'Feedback',
    active: 'Active accounts', verified: 'Accounts with verified email', unverified: 'Accounts awaiting verification', createdInPeriod: 'Accounts created in the period', ceiling: 'Beta account ceiling',
    activeActivations: 'Desktop activations in force', accountsWithActivation: 'Accounts with Desktop activated', activatedInPeriod: 'Activations in the period', activeSyncClients: 'Registered sync clients',
    vaultsWithEncryptedData: 'Vaults with encrypted data', vaultsWrittenInPeriod: 'Vaults written in the period', recordsChangedInPeriod: 'Records changed in the period',
    usedBytes: 'Storage used', ceilingBytes: 'Storage ceiling', usedPercent: 'Ceiling used',
    submissions: 'Feedback submissions', evaluations: 'Ratings received', averageRating: 'Global average', recommendation: 'Recommendation (NPS)', supportOpen: 'Support unresolved',
    categories: 'Feedback by category', category: 'Category', count: 'Submissions', none: 'No submissions in this period yet.',
    feedbackUnavailable: 'The feedback module is unavailable; the other indicators remain valid.',
    problem: 'Problem', suggestion: 'Suggestion', experience: 'General experience', notices: 'How to read these numbers', responses: 'valid responses',
    'submissions-are-not-unique-participants': 'Feedback submissions are not unique participants: one person may submit several times and nobody is identified.',
    'voluntary-samples-do-not-represent-the-market': 'Samples are voluntary and do not represent the market or all users. NPS only appears with at least 10 responses.',
    'desktop-installations-without-account-are-not-visible': 'Desktop installations without an account or activation are not shown: the server only sees what connected to it.',
    'sync-activity-cannot-distinguish-desktop-from-web': 'Encrypted writes do not tell the Desktop from the Web. They show vaults with activity, not people.'
  }
};

function el(tag, attributes = {}, children = []) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(attributes)) {
    if (key === 'text') node.textContent = String(value ?? '');
    else if (key === 'on') for (const [event, handler] of Object.entries(value)) node.addEventListener(event, handler);
    else if (value !== null && value !== false && value !== undefined) node.setAttribute(key, value === true ? '' : String(value));
  }
  for (const child of [children].flat(2)) node.append(child instanceof Node ? child : document.createTextNode(String(child ?? '')));
  return node;
}

export function mountKpis(root, { api, locale = 'pt', session, onAuthenticationFailure = () => {}, requireMfa = () => {} }) {
  const words = labels[locale] ?? labels.pt, t = key => words[key] ?? key;
  const number = value => new Intl.NumberFormat(locale === 'pt' ? 'pt-PT' : 'en-GB', { maximumFractionDigits: 2 }).format(value);
  // 1 GB = 1 000 000 000 bytes (convenção do produto); só apresentação, o valor vem do servidor.
  const bytes = value => value >= 1_000_000_000 ? `${number(value / 1_000_000_000)} GB` : `${number(value / 1_000_000)} MB`;
  let days = '30', data = null, busy = false, message = '', failure = false;
  const canRead = hasPermission(session, 8);

  async function run(work) {
    if (busy) return;
    busy = true; message = ''; failure = false; root.setAttribute('aria-busy', 'true');
    root.querySelectorAll('button,select').forEach(control => control.disabled = true);
    try { await work(); }
    catch (error) {
      if (error.status === 401) { root.replaceChildren(); onAuthenticationFailure(error); return; }
      message = error.code === 'recent-mfa-required' ? t('mfa') : error.status === 503 ? t('unavailable') : t('failed'); failure = true;
    } finally { busy = false; root.removeAttribute('aria-busy'); if (root.isConnected) render(); }
  }
  const load = async () => { data = await api.request(`/kpis?days=${encodeURIComponent(days)}`); };
  const metric = (label, value, help) => el('article', { class: 'admin-metric' }, [
    el('p', { text: t(label) }), el('strong', { text: value === null || value === undefined ? '—' : value }), el('small', { text: help ?? '' })]);
  const section = (title, items) => el('section', { class: 'kpi-section' }, [el('h2', { text: t(title) }), el('div', { class: 'admin-metrics kpi-metrics' }, items)]);

  function render() {
    root.replaceChildren();
    if (!canRead) { root.append(el('p', { text: t('noRead') })); return; }
    root.append(el('p', { class: 'admin-muted', text: t('intro') }));
    if (message) root.append(el('p', { class: failure ? 'admin-notice admin-error' : 'admin-notice', role: failure ? 'alert' : 'status', text: message }));
    const select = el('select', { id: 'kpi-days', name: 'days' }, [['7', 'd7'], ['30', 'd30'], ['90', 'd90']].map(([value, key]) => el('option', { value, selected: value === days, text: t(key) })));
    root.append(el('form', { class: 'feedback-filters', on: { submit: event => { event.preventDefault(); days = select.value; run(load); } } }, [
      el('label', { class: 'admin-field', for: 'kpi-days' }, [el('span', { text: t('days') }), select]),
      el('button', { type: 'submit', class: 'admin-button admin-button-primary', text: t('apply') }),
      el('button', { type: 'button', class: 'admin-button', text: t('export'), on: { click: () => {
        if (!hasRecentMfa(session)) { message = t('mfa'); failure = false; requireMfa(); render(); return; }
        run(async () => { await api.downloadCsv(`/kpis/export?days=${encodeURIComponent(days)}`); });
      } } })]));
    if (!data) { if (!busy) root.append(el('button', { type: 'button', class: 'admin-button', text: t('retry'), on: { click: () => run(load) } })); return; }
    root.append(el('p', { class: 'admin-muted', text: `${t('generated')}: ${data.generatedUtc}` }));
    root.append(el('section', { class: 'admin-card kpi-notices' }, [el('h2', { text: t('notices') }), el('ul', {}, (data.notices ?? []).map(key => el('li', { text: t(key) })))]));
    const a = data.accounts, d = data.desktop, s = data.sync, st = data.storage;
    root.append(
      section('accounts', [metric('active', number(a.active)), metric('verified', number(a.verified)), metric('unverified', number(a.unverified)),
        metric('createdInPeriod', number(a.createdInPeriod)), metric('ceiling', a.ceiling === null ? null : number(a.ceiling))]),
      section('desktop', [metric('activeActivations', number(d.activeActivations)), metric('accountsWithActivation', number(d.accountsWithActivation)),
        metric('activatedInPeriod', number(d.activatedInPeriod)), metric('activeSyncClients', number(d.activeSyncClients))]),
      section('sync', [metric('vaultsWithEncryptedData', number(s.vaultsWithEncryptedData)), metric('vaultsWrittenInPeriod', number(s.vaultsWrittenInPeriod)),
        metric('recordsChangedInPeriod', number(s.recordsChangedInPeriod))]),
      section('storage', [metric('usedBytes', bytes(st.usedBytes)), metric('ceilingBytes', st.ceilingBytes === null ? null : bytes(st.ceilingBytes)),
        metric('usedPercent', st.usedPercent === null ? null : `${number(st.usedPercent)} %`)]));
    if (!data.feedback) { root.append(el('p', { class: 'admin-muted', text: t('feedbackUnavailable') })); return; }
    const f = data.feedback;
    root.append(section('feedback', [metric('submissions', number(f.submissions)), metric('evaluations', number(f.evaluations)),
      metric('averageRating', f.averageRating === null ? null : `${number(f.averageRating)} / 5`),
      metric('recommendation', f.recommendation.score === null ? null : number(f.recommendation.score), `${f.recommendation.count} ${t('responses')}`),
      metric('supportOpen', number(f.supportOpen))]));
    const table = el('table', { class: 'admin-table' }, [el('caption', { text: t('categories') }),
      el('thead', {}, [el('tr', {}, [el('th', { scope: 'col', text: t('category') }), el('th', { scope: 'col', text: t('count') })])]),
      el('tbody', {}, f.categories.map(c => el('tr', {}, [el('th', { scope: 'row', text: t(c.category) }), el('td', { text: number(c.count) })])))]);
    root.append(f.categories.length ? el('div', { class: 'admin-table-scroll', tabindex: '0', 'aria-label': t('categories') }, [table]) : el('p', { text: t('none') }));
  }

  if (canRead) { root.append(el('p', { role: 'status', text: t('loading') })); run(load); } else render();
}
