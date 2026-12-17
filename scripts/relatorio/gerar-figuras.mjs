// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera as figuras do relatório a partir de dados REAIS dos documentos do repositório.
// Cada ponto indica a fonte (diário DEV-xxx, relatórios). Nada é inventado: sem dado, sem figura (ver figuras/PENDENTES.md).
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { COLORS as C, lineChart, hbarChart, vbarChart, svgWrap, text, box, arrow, legend, renderPng } from './lib/charts.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '../..');
const out = path.join(root, 'docs/academic/relatorio/figuras');
fs.mkdirSync(out, { recursive: true });
import { registar } from './figuras-capitulos-6-7.mjs';
const only = process.argv[2];
const jobs = [];
const fig = (name, height, build) => jobs.push({ name, height, build });

// 1 — Resultados das suites ao longo do tempo (passados; fontes: docs/academic/development-diary.md, docs/current-status.md, docs/final-review-2026-11-12.md)
fig('testes-evolucao-suites', 900, () => lineChart({
  height: 900, title: 'Testes aprovados por suite, entre 24/10/2026 e 25/11/2026', yLabel: 'Testes aprovados (n.º)', yMax: 3000, ticks: 6,
  series: [
    { label: 'Unitários (.NET)', color: C.azul, shape: 'circle', points: [
      ['2026-10-24', 1320], ['2026-11-05', 1518], ['2026-11-10', 1522], ['2026-11-12', 2329], ['2026-11-14', 2343], ['2026-11-16', 2400], ['2026-11-17', 2466], ['2026-11-18', 2463], ['2026-11-24', 2516], ['2026-11-25', 2555]].map(([date, value]) => ({ date, value })) },
    { label: 'Web (integração)', color: C.laranja, shape: 'square', points: [
      ['2026-10-24', 293], ['2026-11-05', 665], ['2026-11-10', 960], ['2026-11-12', 1199], ['2026-11-14', 1261], ['2026-11-16', 1369], ['2026-11-18', 1495], ['2026-11-24', 1636], ['2026-11-25', 1747]].map(([date, value]) => ({ date, value })) },
    { label: 'Cliente Web (Node)', color: C.verde, shape: 'triangle', points: [
      ['2026-11-06', 186], ['2026-11-08', 209], ['2026-11-12', 495], ['2026-11-16', 577], ['2026-11-17', 585], ['2026-11-18', 597], ['2026-11-24', 624], ['2026-11-25', 663]].map(([date, value]) => ({ date, value })) }
  ]
}));

// 2 — Linha cronológica (escala ordinal; datas dos ADRs, diário e Git)
fig('linha-cronologica-fases', 640, () => {
  const ev = [
    ['06/09', 'Primeiro commit', 'Base Windows/WPF'],
    ['26/09', 'ADR-0034', 'Camada Application'],
    ['01/10', 'Desktop produto', 'Web mantida'],
    ['10/10', 'ADR-0046', 'Desktop local + Web'],
    ['11/10', 'ADR-0051', 'Licença offline'],
    ['17/10', 'ADR-0052', 'SQL Server (Web)'],
    ['23/10', 'Feedback', 'Documentação académica'],
    ['24/10', 'Extensão', 'Autofill no browser'],
    ['05/11', 'Stripe Sandbox', 'Ciclo comercial'],
    ['07/11', 'ADR-0066', 'Persistência EF/LINQ'],
    ['14/11', 'ADR-0091', 'Direção académica'],
    ['17/11', 'ADR-0092', 'AGPL, sem venda'],
    ['18/11', 'ADR-0096', 'KPIs e feedback'],
    ['24/11', 'ADR-0098', 'Formulário passo a passo'],
    ['25/11', 'Fecho', 'Ensaio das migrations']
  ];
  const W = 1600, H = 640, x0 = 90, x1 = W - 90, y = 320;
  let g = text(60, 48, 'Principais marcos do desenvolvimento (2026, escala ordinal)', { size: 28, weight: 600 });
  g += `<line x1="${x0 - 30}" x2="${x1 + 30}" y1="${y}" y2="${y}" stroke="${C.cinza}" stroke-width="4"/>`;
  ev.forEach((e, i) => {
    const x = x0 + (i * (x1 - x0)) / (ev.length - 1);
    const up = i % 2 === 0;
    const col = i < 8 ? C.azul : i < 11 ? C.laranja : C.verde;
    g += `<line x1="${x}" x2="${x}" y1="${y}" y2="${up ? y - 90 : y + 90}" stroke="${col}" stroke-width="2.5"/>`;
    g += `<circle cx="${x}" cy="${y}" r="11" fill="${col}" stroke="#fff" stroke-width="3"/>`;
    const ty = up ? y - 100 : y + 112;
    g += text(x, ty - (up ? 70 : 0), e[0], { anchor: 'middle', size: 23, weight: 700, fill: col }).replace(/>/, '>');
    g += text(x, ty - (up ? 40 : -26), e[1], { anchor: 'middle', size: 20, weight: 600 });
    g += text(x, ty - (up ? 14 : -52), e[2], { anchor: 'middle', size: 18, fill: C.cinza });
  });
  g += legend([{ label: 'Base e arquitetura (set/out)', color: C.azul }, { label: 'Comercial e persistência (nov)', color: C.laranja }, { label: 'Projeto académico (nov)', color: C.verde }], 60, H - 30);
  return svgWrap(W, H, g, { title: 'Linha cronológica' });
});

// 3 — k6, antes/depois (docs/performance/load-test-2026-11-12.md; diário DEV-066, 067, 068)
fig('k6-antes-depois', 1000, () => {
  const stages = [
    ['12/11 — referência (sem limites)', 30.0, 60.0, '1,72 %'],
    ['14/11 — repetição sequencial', 0.01571, 0.02828, '0 %'],
    ['16/11 — antes do contador', 10.04, 40.47, '11,8 %'],
    ['16/11 — depois do contador', 0.03348, 0.05001, '0 %']
  ];
  const fmt = (v) => v >= 1 ? `${v.toLocaleString('pt-PT', { maximumFractionDigits: 2 })} s` : `${(v * 1000).toLocaleString('pt-PT', { maximumFractionDigits: 2 })} ms`;
  return hbarChart({
    height: 1000, title: 'k6 a 100 utilizadores virtuais: p95 das escritas e dos uploads', xLabel: 'Tempo p95 (escala logarítmica)', log: true, valueFmt: (v) => v >= 1 ? `${v} s` : `${Math.round(v * 1000)} ms`,
    groups: stages.map(s => ({ label: s[0], sub: `pedidos HTTP falhados: ${s[3]}`, values: [{ value: s[1], color: C.azul, text: `escrita ${fmt(s[1])}` }, { value: s[2], color: C.laranja, text: `upload ${fmt(s[2])}` }] })),
    legendItems: [{ label: 'p95 de escrita', color: C.azul, shape: 'square' }, { label: 'p95 de upload', color: C.laranja, shape: 'square' }]
  });
});

// 4 — Artigos da Ajuda (contagem real dos ficheiros)
fig('ajuda-artigos-por-categoria', 760, () => {
  const base = path.join(root, 'docs/help-portal/content');
  const count = (loc) => { const r = {}; const walk = (d, cat) => { for (const e of fs.readdirSync(d, { withFileTypes: true })) { const p = path.join(d, e.name); if (e.isDirectory()) walk(p, cat ?? e.name); else if (e.name.endsWith('.md')) r[cat ?? '(raiz)'] = (r[cat ?? '(raiz)'] ?? 0) + 1; } }; walk(path.join(base, loc), null); return r; };
  const alias = { 'getting-started': 'comecar', 'local-vault': 'cofre-local', security: 'seguranca' };
  const norm = (o) => Object.fromEntries(Object.entries(o).map(([k, v]) => [alias[k] ?? k, v]));
  const pt = norm(count('pt-PT')), en = norm(count('en'));
  const names = { comecar: 'Começar', 'cofre-local': 'Cofre local', seguranca: 'Segurança' };
  const cats = [...new Set([...Object.keys(pt), ...Object.keys(en)])];
  const tp = Object.values(pt).reduce((a, b) => a + b, 0), te = Object.values(en).reduce((a, b) => a + b, 0);
  fs.writeFileSync(path.join(out, 'dados-ajuda.json'), JSON.stringify({ pt, en, totalPt: tp, totalEn: te }, null, 2));
  return hbarChart({
    height: 760, title: `Artigos do Centro de Ajuda por categoria (pt-PT: ${tp}; en: ${te})`, xLabel: 'N.º de artigos', max: 30,
    groups: cats.map(c => ({ label: names[c] ?? c, values: [{ value: pt[c] ?? 0, color: C.azul }, { value: en[c] ?? 0, color: C.laranja }] })),
    legendItems: [{ label: 'Português (pt-PT)', color: C.azul, shape: 'square' }, { label: 'Inglês', color: C.laranja, shape: 'square' }]
  });
});

// 5 — Camadas (AGENTS.md e docs/architecture.md)
fig('arquitetura-camadas', 900, () => {
  const W = 1600; let g = text(60, 48, 'Camadas e sentido das dependências (as setas apontam para a dependência)', { size: 28, weight: 600 });
  g += text(60, 110, 'Desktop (Windows)', { size: 24, weight: 700, fill: C.azul });
  g += box(60, 140, 300, 110, ['Core', 'domínio e criptografia']);
  g += box(430, 140, 300, 110, ['Application', 'casos de uso e portas']);
  g += box(810, 140, 320, 110, ['Infrastructure', 'SQLite, ficheiros, SO']);
  g += box(1210, 140, 320, 110, ['App (WPF)', 'raiz de composição'], { fill: '#FFF4EA', stroke: C.laranja });
  g += arrow(430, 195, 360, 195) + arrow(810, 195, 730, 195) + arrow(1210, 195, 1130, 195);
  g += box(810, 290, 320, 90, ['PocketVault.Sync', 'referenciado só pela raiz'], { fill: '#EEF8F4', stroke: C.verde });
  g += arrow(1300, 250, 1130, 315, { dashed: true });
  g += text(60, 470, 'Web (alojada)', { size: 24, weight: 700, fill: C.azul });
  g += box(60, 500, 300, 110, ['Web.Application', 'casos de uso, catálogo, KPIs']);
  g += box(470, 500, 330, 110, ['Web.Infrastructure', 'EF Core, SQL Server, e-mail']);
  g += box(910, 500, 340, 110, ['Web (ASP.NET Core)', 'Program.cs; API e Razor'], { fill: '#FFF4EA', stroke: C.laranja });
  g += arrow(470, 555, 360, 555) + arrow(910, 555, 800, 555);
  g += box(1330, 500, 220, 110, ['Cliente JS', 'cifra no browser'], { fill: '#EEF8F4', stroke: C.verde });
  g += arrow(1330, 555, 1250, 555, { label: 'serve', labelDy: -12 });
  g += box(60, 700, 480, 90, ['Extensão do browser', 'preencher; guardar dormente'], { fill: '#F5F5F5', stroke: C.cinza });
  g += box(620, 700, 440, 90, ['Site público e Ajuda', 'estáticos (marketing/)'], { fill: '#F5F5F5', stroke: C.cinza });
  g += box(1140, 700, 410, 90, ['Cofre Web ↔ Desktop', 'só ciphertext no servidor'], { fill: '#F5F5F5', stroke: C.cinza });
  return svgWrap(W, 900, g, { title: 'Camadas' });
});

const flow = (title, lanes, steps, H = 780) => {
  const W = 1600; let g = text(60, 48, title, { size: 28, weight: 600 });
  const lh = (H - 110) / lanes.length;
  lanes.forEach((l, i) => {
    const y = 80 + i * lh;
    g += `<rect x="40" y="${y}" width="${W - 80}" height="${lh - 8}" fill="${i % 2 ? '#FAFAFA' : '#F4F8FB'}" stroke="${C.claro}"/>`;
    g += text(60, y + 34, l, { size: 21, weight: 700, fill: C.cinza });
  });
  const n = steps.length, bw = Math.min(250, (W - 220) / n - 24);
  const pos = steps.map((s, i) => ({ x: 120 + i * ((W - 240) / n) + (((W - 240) / n) - bw) / 2, y: 80 + s.lane * lh + (lh - 8 - 110) / 2 + 12, w: bw, h: 110 }));
  steps.forEach((s, i) => { g += box(pos[i].x, pos[i].y, pos[i].w, pos[i].h, s.t, { size: 18, fill: s.k ? '#FFF4EA' : '#F2F7FB', stroke: s.k ? C.laranja : C.azul }); });
  for (let i = 0; i < n - 1; i++) {
    const a = pos[i], b = pos[i + 1];
    g += arrow(a.x + a.w, a.y + a.h / 2, b.x, b.y + b.h / 2, { dashed: steps[i + 1].d });
  }
  return svgWrap(W, H, g, { title });
};

// 6 — Fluxo de ativação do Desktop (ADR-0062/0092 #3; DEV-078)
fig('fluxo-ativacao-desktop', 700, () => flow('Ativação do Desktop com a conta (ADR-0062; DEV-2026-078)',
  ['Desktop (WPF)', 'Browser e servidor Web'],
  [
    { lane: 0, t: ['1. Ecrã de ativação', 'antes do shell'] },
    { lane: 1, t: ['2. Autorização', 'no browser, na conta', 'password/MFA aqui'], k: 1 },
    { lane: 1, t: ['3. Servidor emite', 'a ativação'] },
    { lane: 0, t: ['4. Prova local', 'DPAPI: só ids e datas'] },
    { lane: 0, t: ['5. Uso offline', 'sem nova autenticação'] },
    { lane: 1, t: ['6. Revalidação', 'só retira por recusa', 'explícita'], d: 1 }
  ], 700));

// 7 — Fluxo de sincronização (ADR-0029, 0031, 0041)
fig('fluxo-sincronizacao', 760, () => flow('Sincronização de registos cifrados (ADR-0029, ADR-0031, ADR-0041)',
  ['Cliente (Desktop ou browser)', 'Servidor Web (SQL Server)'],
  [
    { lane: 0, t: ['1. Edição local', 'registo cifrado', 'AES-256-GCM'] },
    { lane: 0, t: ['2. Outbox', 'envio por ação', 'explícita'] },
    { lane: 1, t: ['3. Mutação', 'CAS por revisão', 'e idempotência'], k: 1 },
    { lane: 1, t: ['4. Registo de', 'alterações', 'com cursor'] },
    { lane: 0, t: ['5. Leitura de', 'alterações', 'desde o cursor'] },
    { lane: 0, t: ['6. Conflito?', 'resolução explícita', 'pelo utilizador'], k: 1 }
  ], 760));

// 8 — Fluxo de registo na Web (DEV-030/031; Ajuda: criar-conta-na-web)
fig('fluxo-registo-web', 760, () => flow('Registo na Web em três passos (DEV-2026-030; Ajuda «Criar conta»)',
  ['Browser (cliente)', 'Servidor Web'],
  [
    { lane: 0, t: ['1. Conta', 'e-mail, password', 'da conta, plano'] },
    { lane: 1, t: ['2. Conta criada', 'e prova de e-mail', 'por confirmar'], k: 1 },
    { lane: 0, t: ['3. Authenticator', 'código TOTP', 'de 6 dígitos'] },
    { lane: 0, t: ['4. Password', 'principal (só em', 'memória)'], k: 1 },
    { lane: 0, t: ['5. Cabeçalho do', 'cofre cifrado', 'no cliente'] },
    { lane: 1, t: ['6. Servidor guarda', 'só ciphertext', 'e metadados'] }
  ], 760));

// 9 — Testes por suite (último valor registado em 2026-11-25)
fig('testes-por-suite', 820, () => hbarChart({
  height: 820, title: 'Última execução registada de cada suite (25/11/2026)', xLabel: 'Testes aprovados (n.º)',
  groups: [
    ['Unitários .NET', 2555, C.azul], ['Web, integração (SQL Server)', 1747, C.laranja], ['Desktop, integração', 499, C.laranja], ['Cliente Web (Node)', 663, C.verde],
    ['Extensão do browser', 352, C.verde], ['Site público (marketing)', 116, C.verde], ['Centro de Ajuda', 28, C.verde]
  ].map(([label, value, color]) => ({ label, values: [{ value, color }] })),
  legendItems: [{ label: '.NET unitários', color: C.azul, shape: 'square' }, { label: '.NET integração', color: C.laranja, shape: 'square' }, { label: 'JavaScript (Node)', color: C.verde, shape: 'square' }]
}));

registar(fig);

// Modelos vazios para o capítulo de avaliação com utilizadores (sem dados)
const empty = (name, title, labels, x) => fig(name, 700, () => vbarChart({ height: 700, title, yLabel: 'N.º de respostas', noData: true, yMax: 10, items: labels.map(l => ({ label: l, value: 0, color: C.azul })) }));
empty('modelo-estrelas', 'Distribuição da classificação geral (1 a 5 estrelas) — modelo', ['1', '2', '3', '4', '5']);
empty('modelo-2fa', 'O 2FA faz sentido? — modelo', ['Sim', 'Em parte', 'Não']);
empty('modelo-linguagem', 'A linguagem pareceu boa? — modelo', ['Sim', 'Em parte', 'Não']);
fig('modelo-evolucao', 700, () => lineChart({ height: 700, title: 'Submissões por semana — modelo', yLabel: 'Submissões', noData: true, yMax: 10, series: [{ label: 'Submissões', color: C.azul, shape: 'circle', points: [{ date: '2026-01-01', value: 0 }, { date: '2026-01-29', value: 0 }] }] }));
empty('modelo-categorias', 'Submissões por categoria — modelo', ['Problema', 'Sugestão', 'Experiência']);

const run = jobs.filter(j => !only || j.name === only);
for (const j of run) {
  const svg = j.build();
  await renderPng(svg, path.join(out, `${j.name}.png`), { width: 1600, height: j.height });
  console.log('figura', j.name);
}
