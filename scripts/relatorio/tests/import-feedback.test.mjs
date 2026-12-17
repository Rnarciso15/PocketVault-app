// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Testes do importador com o CSV SINTÉTICO (nunca com dados reais).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { parseCsv, analyseFeedback, analyseKpis, redact, buildMarkdown, AVISOS } from '../import-feedback.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const dados = path.resolve(here, '../../../docs/academic/relatorio/dados');
const sint = parseCsv(fs.readFileSync(path.join(dados, 'exemplo-sintetico.csv'), 'utf8'));

test('parseCsv lê BOM, aspas, CRLF e remove a neutralização de fórmulas', () => {
  const rows = parseCsv('﻿a,b\r\n"x, y","he said ""hi"""\r\n"\'=cmd",z\r\n');
  assert.deepEqual(rows, [{ a: 'x, y', b: 'he said "hi"' }, { a: '=cmd', b: 'z' }]);
});

test('analyseFeedback: contagens do exemplo sintético e exclusão do suporte', () => {
  const a = analyseFeedback(sint);
  assert.equal(a.n, 14);
  assert.equal(a.ignoredSupport, 1);
  assert.deepEqual(a.rating, [1, 1, 3, 5, 4]);
  assert.equal(a.ratings, 14);
  assert.ok(Math.abs(a.mean - 52 / 14) < 1e-9);
  assert.deepEqual(a.twoFactor, { yes: 8, partly: 4, no: 2 });
  assert.deepEqual(a.language, { yes: 9, partly: 3, no: 2 });
  assert.equal(a.hasNew, true);
});

test('NPS só com pelo menos 10 respostas válidas', () => {
  const few = analyseFeedback(sint.slice(0, 9));
  assert.equal(few.nps.value, null);
  assert.equal(few.nps.n, 9);
  const full = analyseFeedback(sint);
  assert.equal(full.nps.n, 14);
  assert.equal(full.nps.value, Math.round(100 * (7 - 3) / 14)); // promotores 9–10: 7; detratores 0–6: 3 (3, 6 e 2)
  const md = buildMarkdown(few, null, { sintetico: true });
  assert.match(md, /não calculado/);
});

test('citações: e-mails, ligações e números são removidos', () => {
  assert.equal(redact('fala com a@b.pt ou +351 912 345 678 em https://x.pt/y'), 'fala com [e-mail removido] ou [número removido] em [ligação removida]');
  const a = analyseFeedback(sint);
  const all = a.quotes.map(q => q.text).join('\n');
  assert.doesNotMatch(all, /@|https?:/);
});

test('o fragmento nunca contém nome, e-mail nem identificadores e traz todos os avisos', () => {
  const md = buildMarkdown(analyseFeedback(sint), null, { sintetico: true });
  assert.doesNotMatch(md, /example\.invalid|SINTETICO-0/);
  for (const aviso of AVISOS) assert.ok(md.includes(aviso));
  assert.match(md, /DADOS SINTÉTICOS/);
});

test('analyseKpis ordena instantâneos e devolve o mais recente', () => {
  const k = analyseKpis([parseCsv(fs.readFileSync(path.join(dados, 'exemplo-sintetico-kpis.csv'), 'utf8'))]);
  assert.equal(k.snapshots.length, 2);
  assert.equal(k.latest.metrics['accounts/active'], 18);
  assert.equal(k.latest.metrics['storage/used-percent'], 0.6);
  assert.equal(k.latest.notices.length, 1);
});

test('CLI --sintetico gera Markdown e PNG num diretório temporário', () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'pv-aval-'));
  try {
    const out = path.join(tmp, 'out'), fig = path.join(tmp, 'fig');
    execFileSync(process.execPath, [path.join(here, '../import-feedback.mjs'), '--sintetico', '--dir', dados, '--out', out, '--fig', fig], { stdio: 'pipe' });
    assert.ok(fs.existsSync(path.join(out, 'resultados.md')));
    assert.ok(fs.existsSync(path.join(out, 'citacoes.md')));
    for (const f of ['estrelas', '2fa', 'linguagem', 'evolucao', 'categorias', 'nps', 'kpis-evolucao']) {
      const p = path.join(fig, `aval-${f}.png`);
      assert.ok(fs.existsSync(p), p);
      assert.equal(fs.readFileSync(p).readUInt32BE(16), 1600); // largura do PNG
    }
  } finally { fs.rmSync(tmp, { recursive: true, force: true }); }
});
