// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Figuras pedidas pelos capítulos 6 e 7 (dados exatamente dos Quadros 6.1, 7.3 e 7.4 desses capítulos).
import { COLORS as C, lineChart, svgWrap, text, legend } from './lib/charts.mjs';

export function registar(fig) {
  // Figura 6.1 — cronologia (Quadro 6.1): uma barra por intervalo, losango para datas únicas
  fig('cronologia-fases-quadro-6-1', 980, () => {
    const rows = [
      ['2026-09-07', null, 'Primeiras correções Git'], ['2026-09-26', null, 'Camada Application'], ['2026-10-01', '2026-10-07', 'Desktop instalado; cloud-first'],
      ['2026-10-10', null, 'Consolidação e ADR-0046'], ['2026-10-11', null, 'Fases 2A a 2E'], ['2026-10-11', '2026-10-15', 'Fases 3A e 3B'], ['2026-10-17', '2026-10-21', 'SQL Server'],
      ['2026-10-22', '2026-10-23', 'Landing e feedback'], ['2026-10-24', null, 'Auditoria integral; autofill; harness'], ['2026-10-30', null, 'Edição de notas e documentos'],
      ['2026-11-05', null, 'Ciclo Stripe; e-mail; recuperação'], ['2026-11-06', null, 'Entrada, registo, cofre Web'], ['2026-11-10', null, 'EF Core/LINQ (17 adaptadores)'],
      ['2026-11-12', null, 'Revisão final e endurecimento'], ['2026-11-13', '2026-11-17', 'SQLite→EF (T13)'], ['2026-11-14', '2026-11-16', 'Impasses SQL e carga k6'],
      ['2026-11-17', null, 'Extensão pt-PT/EN; ativação online'], ['2026-11-18', null, 'Auditoria e revisão .NET'], ['2026-11-24', null, 'Tutorial, Ajuda, Família, G-WIRE, feedback'],
      ['2026-11-25', null, 'Ensaios de migração; validação visual; formulários']];
    const W = 1600, H = 980, L = 560, R = 90, T = 90, B = 90;
    const d0 = Date.parse('2026-09-01'), d1 = Date.parse('2026-11-30');
    const X = (d) => L + ((Date.parse(d) - d0) / (d1 - d0)) * (W - L - R);
    const rh = (H - T - B) / rows.length;
    let g = text(40, 46, 'Cronologia das fases de desenvolvimento (2026), a partir do Quadro 6.1', { size: 28, weight: 600 });
    for (const m of ['2026-09-01', '2026-10-01', '2026-11-01', '2026-11-30']) {
      const x = X(m);
      g += `<line x1="${x}" x2="${x}" y1="${T - 12}" y2="${H - B}" stroke="${C.claro}"/>`;
      g += text(x, H - B + 34, `${m.slice(8, 10)}/${m.slice(5, 7)}`, { anchor: 'middle', size: 20, fill: C.cinza });
    }
    rows.forEach((r, i) => {
      const y = T + i * rh + rh / 2;
      const col = r[0] < '2026-10-24' ? C.azul : r[0] < '2026-11-14' ? C.laranja : C.verde;
      g += text(L - 16, y + 7, r[2], { anchor: 'end', size: 20 });
      if (r[1]) g += `<rect x="${X(r[0])}" y="${y - 10}" width="${Math.max(X(r[1]) - X(r[0]), 8)}" height="20" rx="5" fill="${col}"/>`;
      else g += `<path d="M${X(r[0])} ${y - 11} l11 11 l-11 11 l-11 -11 z" fill="${col}" stroke="#fff" stroke-width="2"/>`;
      const lab = r[1] ? `${r[0].slice(8)}/${r[0].slice(5, 7)} a ${r[1].slice(8)}/${r[1].slice(5, 7)}` : `${r[0].slice(8)}/${r[0].slice(5, 7)}`;
      g += text((r[1] ? X(r[1]) : X(r[0])) + 20, y + 7, lab, { size: 18, fill: C.cinza });
    });
    g += `<line x1="${L}" x2="${W - R}" y1="${H - B}" y2="${H - B}" stroke="${C.cinza}"/>`;
    g += legend([{ label: 'até 23/10', color: C.azul }, { label: '24/10 a 13/11', color: C.laranja }, { label: 'a partir de 14/11', color: C.verde }], L, H - 24);
    return svgWrap(W, H, g, { title: 'Cronologia das fases' });
  });

  // Figura 7.1 — evolução (Quadro 7.3; n/r omitido)
  const pts = (a) => a.map(([date, value]) => ({ date, value }));
  fig('testes-evolucao-quadro-7-3', 900, () => lineChart({
    height: 900, title: 'Evolução do número de testes aprovados por suite (dados do Quadro 7.3)', yLabel: 'Testes aprovados (n.º)', yMax: 3000, ticks: 6,
    series: [
      { label: 'Web.IntegrationTests', color: C.laranja, shape: 'square', points: pts([['2026-10-24', 293], ['2026-11-05', 665], ['2026-11-10', 960], ['2026-11-12', 1254], ['2026-11-14', 1261], ['2026-11-17', 1369], ['2026-11-24', 1555], ['2026-11-25', 1740]]) },
      { label: 'UnitTests', color: C.azul, shape: 'circle', points: pts([['2026-10-24', 1320], ['2026-11-05', 1518], ['2026-11-10', 1522], ['2026-11-12', 2329], ['2026-11-14', 2343], ['2026-11-17', 2400], ['2026-11-24', 2512], ['2026-11-25', 2555]]) },
      { label: 'IntegrationTests Desktop', color: C.verde, shape: 'triangle', points: pts([['2026-10-24', 401], ['2026-11-05', 427], ['2026-11-12', 443], ['2026-11-14', 461], ['2026-11-17', 461], ['2026-11-24', 499], ['2026-11-25', 499]]) }
    ]
  }));

  // Figura 7.2 — antes/depois (Quadro 7.4, linhas de 18/11/2026)
  fig('impasses-latencia-antes-depois', 760, () => {
    const W = 1600, H = 760;
    let g = text(40, 46, 'Latência (k6, 100 VUs) e grafos de impasse (smoke de 40 clientes), antes e depois de 18/11/2026', { size: 28, weight: 600 });
    const panel = (x0, w, title, cats, mx, ylab) => {
      const T = 150, B = 120, h = H - T - B; const Y = (v) => T + h - (v / mx) * h;
      let o = text(x0 + w / 2, 110, title, { anchor: 'middle', size: 23, weight: 600 });
      for (let i = 0; i <= 4; i++) { const v = (mx / 4) * i; o += `<line x1="${x0}" x2="${x0 + w}" y1="${Y(v)}" y2="${Y(v)}" stroke="${C.claro}"/>` + text(x0 - 10, Y(v) + 7, String(Math.round(v)), { anchor: 'end', size: 19, fill: C.cinza }); }
      o += text(x0 - 70, T + h / 2, ylab, { anchor: 'middle', size: 19, fill: C.cinza, rotate: -90 });
      const slot = w / cats.length;
      cats.forEach((c, i) => {
        [['antes', c.a, C.azul], ['depois', c.d, C.laranja]].forEach(([, v, col], j) => {
          const bw = Math.min(slot * 0.32, 90); const bx = x0 + i * slot + slot / 2 - bw - 4 + j * (bw + 8);
          o += `<rect x="${bx}" y="${Y(v)}" width="${bw}" height="${Math.max(T + h - Y(v), 1.5)}" rx="4" fill="${col}"/>` + text(bx + bw / 2, Y(v) - 10, String(v).replace('.', ','), { anchor: 'middle', size: 20, weight: 600 });
        });
        o += text(x0 + i * slot + slot / 2, T + h + 36, c.l, { anchor: 'middle', size: 20 });
      });
      return o + `<line x1="${x0}" x2="${x0 + w}" y1="${T + h}" y2="${T + h}" stroke="${C.cinza}"/>`;
    };
    g += panel(150, 640, '(a) k6 autenticado a 100 VUs', [{ l: 'p95 (ms)', a: 29.5, d: 22.8 }, { l: 'p99 (ms)', a: 78.8, d: 40.8 }], 100, 'Latência (ms)');
    g += panel(960, 580, '(b) Grafos de impasse XE (smoke de 40 clientes)', [{ l: 'Corrida 1', a: 2, d: 0 }, { l: 'Corrida 2', a: 3, d: 0 }], 4, 'Grafos (n.º)');
    g += legend([{ label: 'antes (leituras serializáveis)', color: C.azul, shape: 'square' }, { label: 'depois (READCOMMITTEDLOCK)', color: C.laranja, shape: 'square' }], 150, H - 30);
    g += text(W - 40, H - 30, 'Máquina partilhada; diferenças de p95 dentro do ruído.', { anchor: 'end', size: 18, fill: C.cinza });
    return svgWrap(W, H, g, { title: 'Antes e depois' });
  });
}
