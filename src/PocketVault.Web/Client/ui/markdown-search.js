// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Procurar e substituir no editor de notas.
//
// Decisão (docs/markdown-editor-usability-2026-11-11.md, «Web 2»): procura-se no texto VISÍVEL de cada linha — os
// marcadores escondidos (`#`, `- [ ]`, `**`, `[`…`](url)`, cercas, barras de tabela) não contam — e cada ocorrência é
// mapeada para o Markdown guardado. Uma ocorrência que atravessa um marcador (p. ex. «dois três» em `**dois** três`) é
// encontrada mas não é «contígua»: substituí-la partiria a formatação, por isso substituir só toca nas contíguas e diz
// quantas ficaram de fora. Não há ocorrências entre linhas. Sem DOM: testável em Node.
import { classifyLine, parseInlines } from "./markdown-model.js";
import { detectTables } from "./markdown-table.js";

export const MAX_MATCHES = 10000;
const HIDDEN_LINES = new Set(["fence", "fence-close", "hr"]);
const PREFIXED = new Set(["heading", "bullet", "ordered", "task", "quote"]);

function inlineMarkers(raw, from, to, out) {
    const walk = list => {
        for (const node of list) {
            if (node.t === "text") continue;
            out.push(node.open, node.close);
            if (node.children) walk(node.children);
        }
    };
    if (to > from) walk(parseInlines(raw, from, to));
}

function hiddenRanges(raw, block, table) {
    if (HIDDEN_LINES.has(block.kind) || table?.role === "delim") return [[0, raw.length]];
    if (block.kind === "code" || block.kind === "blank") return [];
    const ranges = [];
    if (table) {
        let at = 0;
        for (const cell of table.cells) {
            ranges.push([at, cell.cs]);
            inlineMarkers(raw, cell.cs, cell.ce, ranges);
            at = cell.ce;
        }
        ranges.push([at, raw.length]);
    } else {
        const prefix = PREFIXED.has(block.kind) ? block.prefix : 0;
        if (prefix > 0) ranges.push([0, prefix]);
        inlineMarkers(raw, prefix, raw.length, ranges);
    }
    return ranges.filter(([s, e]) => e > s).sort((a, b) => a[0] - b[0]);
}

/// Para cada linha: { text, map } — o texto visível e, para cada carácter visível, a sua posição no Markdown.
export function visibleLines(value) {
    const lines = value.split("\n");
    const blocks = new Array(lines.length);
    let fence = null;
    for (let index = 0; index < lines.length; index++) {
        const result = classifyLine(lines[index], fence);
        blocks[index] = result.block;
        fence = result.fence;
    }
    const tables = detectTables(lines, blocks.map(block => block.kind));
    const out = new Array(lines.length);
    let offset = 0;
    for (let index = 0; index < lines.length; index++) {
        const raw = lines[index];
        const hidden = hiddenRanges(raw, blocks[index], tables[index]);
        let text = "";
        const map = [];
        let at = 0;
        const keep = (from, to) => { if (to > from) { text += raw.slice(from, to); for (let position = from; position < to; position++) map.push(offset + position); } };
        for (const [start, end] of hidden) {
            keep(at, Math.max(at, start));
            at = Math.max(at, end);
        }
        keep(at, raw.length);
        out[index] = { text, map };
        offset += raw.length + 1;
    }
    return out;
}

const escapeRegExp = value => value.replace(/[.*+?^${}()|[\]\\/]/g, "\\$&");

/// Ocorrências de `query`: [{ start, end, contiguous }] no Markdown guardado, por ordem, até MAX_MATCHES.
export function findMatches(value, query, { caseSensitive = false, wholeWord = false } = {}) {
    if (typeof query !== "string" || query === "" || query.includes("\n")) return [];
    const body = escapeRegExp(query);
    const source = wholeWord ? `(?<![\\p{L}\\p{N}_])${body}(?![\\p{L}\\p{N}_])` : body;
    const pattern = new RegExp(source, caseSensitive ? "gu" : "giu");
    const matches = [];
    for (const line of visibleLines(value)) {
        if (line.text.length < query.length) continue;
        pattern.lastIndex = 0;
        for (let match = pattern.exec(line.text); match !== null; match = pattern.exec(line.text)) {
            const from = match.index;
            const to = from + match[0].length;
            if (to === from) { pattern.lastIndex++; continue; }
            const start = line.map[from];
            const end = line.map[to - 1] + 1;
            matches.push({ start, end, contiguous: end - start === to - from });
            if (matches.length >= MAX_MATCHES) return matches;
        }
    }
    return matches;
}

/// Substitui uma ocorrência contígua; devolve o estado com o texto novo selecionado, ou null.
export function replaceOne(value, match, replacement) {
    if (!match?.contiguous) return null;
    const text = String(replacement ?? "").replace(/\r\n?|\n/g, " ");
    return { value: value.slice(0, match.start) + text + value.slice(match.end), selectionStart: match.start, selectionEnd: match.start + text.length };
}

/// Substitui todas as ocorrências contíguas (um único passo para o desfazer de quem chama).
export function replaceAll(value, matches, replacement) {
    const text = String(replacement ?? "").replace(/\r\n?|\n/g, " ");
    // Uma só passagem (as ocorrências vêm por ordem e sem sobreposição): medido no Chromium, recortar o texto a cada
    // ocorrência custava ~1,1 s com ~6 600 ocorrências numa nota de 10 000 linhas.
    const parts = [];
    let at = 0;
    let replaced = 0;
    let first = -1;
    for (const match of matches) {
        if (!match.contiguous || match.start < at) continue;
        parts.push(value.slice(at, match.start), text);
        at = match.end;
        replaced++;
        if (first < 0) first = match.start;
    }
    parts.push(value.slice(at));
    const result = parts.join("");
    const caret = first < 0 ? 0 : first;
    return { value: result, replaced, skipped: matches.length - replaced, selectionStart: caret, selectionEnd: first < 0 ? 0 : caret + text.length };
}
