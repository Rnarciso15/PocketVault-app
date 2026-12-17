// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Tabelas GFM do editor de notas: deteção conservadora e operações puras sobre o texto.
//
// Uma tabela só é tabela quando tem cabeçalho, linha de alinhamento válida (`---`, `:--`, `--:`, `:-:`) e todas as
// linhas com o mesmo número de colunas (1 a MAX_TABLE_COLUMNS); qualquer outra coisa fica texto cru, intacta.
// As operações devolvem um estado { value, selectionStart, selectionEnd } ou null quando não se aplicam. Linhas que
// uma operação não toca ficam byte a byte; só as operações de colunas reescrevem a tabela em forma normalizada.
// Sem DOM: testável em Node.
import { classifyLine } from "./markdown-model.js";

export const MAX_TABLE_COLUMNS = 12;
const DELIMITER = /^:?-+:?$/;
const TOKENS = Object.freeze({ none: "---", left: ":---", right: "---:", center: ":---:" });
const state = (value, selectionStart, selectionEnd = selectionStart) => ({ value, selectionStart, selectionEnd });

/// Células de uma linha: { s, e } é o troço entre barras, { cs, ce } o conteúdo sem espaços. Null sem barras.
export function splitRow(raw) {
    const pipes = [];
    for (let at = 0; at < raw.length; at++) {
        if (raw[at] === "\\") { at++; continue; }
        if (raw[at] === "|") pipes.push(at);
    }
    if (pipes.length === 0) return null;
    const bounds = [-1, ...pipes, raw.length];
    const cells = [];
    for (let index = 0; index < bounds.length - 1; index++) {
        const s = bounds[index] + 1;
        const e = bounds[index + 1];
        const blank = raw.slice(s, e).trim() === "";
        if (blank && index === 0) continue; // barra inicial
        if (blank && index === bounds.length - 2) continue; // barra final
        let cs = s;
        let ce = e;
        while (cs < ce && (raw[cs] === " " || raw[cs] === "\t")) cs++;
        while (ce > cs && (raw[ce - 1] === " " || raw[ce - 1] === "\t")) ce--;
        if (cs === ce) cs = ce = Math.min(s + 1, e);
        cells.push({ s, e, cs, ce });
    }
    return cells;
}

function alignOf(content) {
    const left = content.startsWith(":");
    const right = content.endsWith(":") && content.length > 1;
    return left && right ? "center" : left ? "left" : right ? "right" : "none";
}

/// Para cada linha, null ou { role: "head" | "delim" | "body", cols, align, cells, last, row }.
export function detectTables(lines, kinds) {
    const result = new Array(lines.length).fill(null);
    let index = 0;
    while (index < lines.length - 1) {
        if (kinds[index] !== "paragraph" || kinds[index + 1] !== "paragraph" || !lines[index].includes("|") || !lines[index + 1].includes("|")) { index++; continue; }
        const head = splitRow(lines[index]);
        const delimiter = splitRow(lines[index + 1]);
        const cols = head?.length ?? 0;
        if (!head || !delimiter || delimiter.length !== cols || cols < 1 || cols > MAX_TABLE_COLUMNS
            || !delimiter.every(cell => DELIMITER.test(lines[index + 1].slice(cell.cs, cell.ce)))) { index++; continue; }
        const rows = [head, delimiter];
        let end = index + 2;
        let valid = true;
        while (end < lines.length && kinds[end] === "paragraph" && lines[end].includes("|")) {
            const cells = splitRow(lines[end]);
            if (cells.length !== cols) valid = false;
            rows.push(cells);
            end++;
        }
        if (valid) {
            const align = delimiter.map(cell => alignOf(lines[index + 1].slice(cell.cs, cell.ce)));
            rows.forEach((cells, offset) => {
                result[index + offset] = { role: offset === 0 ? "head" : offset === 1 ? "delim" : "body", cols, align, cells, last: index + offset === end - 1, row: offset };
            });
        }
        index = end;
    }
    return result;
}

function lineStarts(lines) {
    const starts = new Array(lines.length);
    let offset = 0;
    for (let index = 0; index < lines.length; index++) { starts[index] = offset; offset += lines[index].length + 1; }
    return starts;
}

/// A tabela onde está `caret`: linhas, início, coluna e linha do cursor (row 0 = cabeçalho, 1 = alinhamento).
export function tableAt(value, caret) {
    const lines = value.split("\n");
    const starts = lineStarts(lines);
    let line = 0;
    while (line < lines.length - 1 && starts[line + 1] <= caret) line++;
    if (!lines[line].includes("|")) return null;
    let low = line;
    while (low > 0 && lines[low - 1].includes("|")) low--;
    let high = line;
    while (high < lines.length - 1 && lines[high + 1].includes("|")) high++;
    let fence = null;
    for (let index = 0; index < low; index++) fence = classifyLine(lines[index], fence).fence;
    const kinds = [];
    for (let index = low; index <= high; index++) { const result = classifyLine(lines[index], fence); fence = result.fence; kinds.push(result.block.kind); }
    const info = detectTables(lines.slice(low, high + 1), kinds);
    const here = info[line - low];
    if (!here) return null;
    const first = line - here.row;
    let last = line;
    while (!info[last - low].last) last++;
    const x = caret - starts[line];
    let col = here.cells.findIndex(cell => x <= cell.e);
    if (col < 0) col = here.cells.length - 1;
    const rows = [];
    for (let index = first; index <= last; index++) rows.push({ line: index, start: starts[index], raw: lines[index], cells: info[index - low].cells });
    return { lines, starts, first, last, rows, cols: here.cols, align: here.align, row: line - first, col };
}

const selectCell = (value, row, col) => state(value, row.start + row.cells[col].cs, row.start + row.cells[col].ce);
const emptyRow = cols => `|${"  |".repeat(cols)}`;
const endOf = row => row.start + row.raw.length;

/// Tab / Shift+Tab: célula seguinte/anterior (selecionando o conteúdo). Tab na última célula acrescenta uma linha.
export function moveCell({ value, selectionStart }, backward) {
    const table = tableAt(value, selectionStart);
    if (!table) return null;
    const order = [];
    table.rows.forEach((row, index) => { if (index !== 1) for (let col = 0; col < table.cols; col++) order.push([index, col]); });
    const row = table.row === 1 ? 2 : table.row;
    let position = order.findIndex(([r, c]) => r === row && c === table.col);
    if (position < 0) position = 0;
    if (backward) {
        if (position === 0 && table.row !== 1) return null;
        const [r, c] = order[Math.max(0, position - 1)];
        return selectCell(value, table.rows[r], c);
    }
    if (position === order.length - 1) {
        const end = endOf(table.rows[table.rows.length - 1]);
        const text = `\n${emptyRow(table.cols)}`;
        return state(value.slice(0, end) + text + value.slice(end), end + 3);
    }
    const [r, c] = order[position + 1];
    return selectCell(value, table.rows[r], c);
}

/// Enter: mesma coluna na linha seguinte; na última linha sai da tabela para uma linha nova (ou vazia já existente).
export function tableEnter({ value, selectionStart }) {
    const table = tableAt(value, selectionStart);
    if (!table) return null;
    const next = table.row === 0 ? 2 : table.row + 1;
    if (next < table.rows.length) return selectCell(value, table.rows[next], Math.min(table.col, table.cols - 1));
    const end = endOf(table.rows[table.rows.length - 1]);
    const following = table.lines[table.last + 1];
    if (following !== undefined && following.trim() === "") return state(value, end + 1);
    return state(value.slice(0, end) + "\n" + value.slice(end), end + 1);
}

export function insertRow({ value, selectionStart }, below) {
    const table = tableAt(value, selectionStart);
    if (!table || (!below && table.row <= 1)) return null;
    const text = emptyRow(table.cols);
    if (below) {
        const end = endOf(table.rows[Math.max(1, table.row)]);
        return state(value.slice(0, end) + "\n" + text + value.slice(end), end + 3);
    }
    const start = table.rows[table.row].start;
    return state(value.slice(0, start) + text + "\n" + value.slice(start), start + 2);
}

export function deleteRow({ value, selectionStart }) {
    const table = tableAt(value, selectionStart);
    if (!table || table.row <= 1) return null;
    const row = table.rows[table.row];
    const next = value.slice(0, row.start - 1) + value.slice(endOf(row));
    const previous = table.rows[table.row - 1 === 1 ? 0 : table.row - 1];
    return state(next, previous.start + previous.cells[Math.min(table.col, table.cols - 1)].cs);
}

/// Reescreve a tabela inteira a partir de conteúdos por linha (forma normalizada `| a | b |`).
function rewrite(value, table, contents, align, focusRow, focusCol) {
    const lines = contents.map((cells, index) => (index === 1 ? `| ${align.map(name => TOKENS[name]).join(" | ")} |` : `| ${cells.join(" | ")} |`));
    const start = table.rows[0].start;
    const end = endOf(table.rows[table.rows.length - 1]);
    const text = lines.join("\n");
    const result = value.slice(0, start) + text + value.slice(end);
    let offset = start;
    for (let index = 0; index < focusRow; index++) offset += lines[index].length + 1;
    const cell = splitRow(lines[focusRow])[focusCol];
    return state(result, offset + cell.cs, offset + cell.ce);
}

const contentsOf = table => table.rows.map(row => row.cells.map(cell => row.raw.slice(cell.cs, cell.ce)));

export function insertColumn({ value, selectionStart }, right) {
    const table = tableAt(value, selectionStart);
    if (!table || table.cols >= MAX_TABLE_COLUMNS) return null;
    const at = right ? table.col + 1 : table.col;
    const contents = contentsOf(table).map(cells => { const copy = [...cells]; copy.splice(at, 0, ""); return copy; });
    const align = [...table.align];
    align.splice(at, 0, "none");
    const focus = table.row === 1 ? 0 : table.row;
    const result = rewrite(value, table, contents, align, focus, at);
    return state(result.value, result.selectionStart);
}

export function deleteColumn({ value, selectionStart }) {
    const table = tableAt(value, selectionStart);
    if (!table) return null;
    if (table.cols === 1) {
        const start = table.rows[0].start;
        const end = endOf(table.rows[table.rows.length - 1]);
        const next = end < value.length ? value.slice(0, start) + value.slice(end + 1) : value.slice(0, Math.max(0, start - 1)) + value.slice(end);
        return state(next, Math.min(start, next.length));
    }
    const contents = contentsOf(table).map(cells => cells.filter((_, index) => index !== table.col));
    const align = table.align.filter((_, index) => index !== table.col);
    const focus = table.row === 1 ? 0 : table.row;
    return rewrite(value, table, contents, align, focus, Math.min(table.col, table.cols - 2));
}

/// Alinha a coluna do cursor ("left", "center", "right" ou "none"): só muda a célula da linha de alinhamento.
export function alignColumn({ value, selectionStart, selectionEnd }, align) {
    const table = tableAt(value, selectionStart);
    if (!table || !Object.hasOwn(TOKENS, align)) return null;
    const row = table.rows[1];
    const cell = row.cells[table.col];
    const from = row.start + cell.cs;
    const to = row.start + cell.ce;
    const token = TOKENS[align];
    if (alignOf(value.slice(from, to)) === align) return state(value, selectionStart, selectionEnd);
    const shift = position => (position > to ? position + token.length - (to - from) : position);
    return state(value.slice(0, from) + token + value.slice(to), shift(selectionStart), shift(selectionEnd));
}

/// Tabela 3×3 nova (cabeçalho + 2 linhas), separada do texto à volta por linhas em branco.
export function insertTable({ value, selectionStart: start, selectionEnd: end }, cols = 3, bodyRows = 2) {
    const before = value.slice(0, start);
    const after = value.slice(end);
    const header = Array.from({ length: cols }, (_, index) => `Coluna ${index + 1}`);
    const lines = [`| ${header.join(" | ")} |`, `| ${new Array(cols).fill("---").join(" | ")} |`];
    for (let index = 0; index < bodyRows; index++) lines.push(emptyRow(cols));
    const previous = before.split("\n").pop();
    const lead = before === "" ? "" : !before.endsWith("\n") ? "\n\n" : previous.trim() === "" ? "" : "\n";
    const trail = after !== "" && !after.startsWith("\n") ? "\n\n" : "\n";
    const text = lead + lines.join("\n") + trail;
    const first = start + lead.length + 2;
    return state(before + text + after, first, first + header[0].length);
}
