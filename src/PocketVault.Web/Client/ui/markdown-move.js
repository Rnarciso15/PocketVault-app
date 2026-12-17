// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Mover, reordenar e duplicar no editor de notas (Alt+Shift+↑/↓, Ctrl+Shift+D, arrastar pela pega).
//
// A «unidade» que se move é: um item de lista com os seus subitens; um bloco de código inteiro (cercas incluídas); uma
// tabela inteira (a partir do cabeçalho ou do alinhamento) ou uma linha do corpo da tabela (que só troca com outra
// linha do corpo); ou uma linha. Depois de mover, as listas numeradas afetadas são renumeradas a partir do menor
// número de cada nível. Operações puras sobre o texto; sem DOM.
import { classifyLine } from "./markdown-model.js";
import { detectTables } from "./markdown-table.js";

const LIST = new Set(["bullet", "ordered", "task"]);
const CODE = new Set(["code", "fence", "fence-close"]);

function analyse(lines) {
    const blocks = new Array(lines.length);
    let fence = null;
    for (let index = 0; index < lines.length; index++) {
        const result = classifyLine(lines[index], fence);
        blocks[index] = result.block;
        fence = result.fence;
    }
    return { blocks, tables: detectTables(lines, blocks.map(block => block.kind)) };
}

function tableRange(tables, index) {
    const start = index - tables[index].row;
    let end = index;
    while (!tables[end].last) end++;
    return [start, end + 1];
}

function unitOf({ blocks, tables }, index, wholeTable = false) {
    const lines = blocks.length;
    const table = tables[index];
    if (table) return table.role === "body" && !wholeTable ? [index, index + 1] : tableRange(tables, index);
    const kind = blocks[index].kind;
    if (CODE.has(kind)) {
        let from = index;
        while (from > 0 && blocks[from].kind !== "fence") from--;
        let to = index;
        while (to < lines - 1 && blocks[to].kind !== "fence-close") to++;
        return [from, to + 1];
    }
    if (LIST.has(kind)) {
        const indent = blocks[index].indent;
        let end = index + 1;
        while (end < lines && LIST.has(blocks[end].kind) && blocks[end].indent > indent) end++;
        return [index, end];
    }
    return [index, index + 1];
}

/// [início, fim) da unidade que contém a linha `index` (as linhas do texto em `lines`).
export function unitAt(lines, index) { return unitOf(analyse(lines), index); }

const lineOf = (value, offset) => { let count = 0; for (let at = value.indexOf("\n"); at >= 0 && at < offset; at = value.indexOf("\n", at + 1)) count++; return count; };
const startOf = (lines, line) => { let offset = 0; for (let index = 0; index < line; index++) offset += lines[index].length + 1; return offset; };

function selectionLines(value, start, end) {
    const reference = end > start && value[end - 1] === "\n" ? end - 1 : end;
    return [lineOf(value, start), lineOf(value, reference)];
}

/// Renumera as listas numeradas: cada grupo (mesmo nível, sem linha de outro tipo pelo meio) começa no seu menor número.
export function renumberOrdered(text) {
    const lines = text.split("\n");
    const stack = [];
    const finalize = group => {
        if (!group.ordered || group.items.length === 0) return;
        let number = Math.min(...group.items.map(item => item.number));
        for (const item of group.items) {
            lines[item.line] = lines[item.line].replace(/^( *)\d{1,9}\./, `$1${number}.`);
            number++;
        }
    };
    const closeDeeper = indent => { while (stack.length && stack[stack.length - 1].indent > indent) finalize(stack.pop()); };
    lines.forEach((line, index) => {
        const ordered = /^( *)(\d{1,9})\.[ \t]/.exec(line);
        const other = ordered ? null : /^( *)[-*][ \t]/.exec(line);
        if (!ordered && !other) { while (stack.length) finalize(stack.pop()); return; }
        const indent = (ordered ?? other)[1].length;
        closeDeeper(indent);
        let top = stack[stack.length - 1];
        if (top && top.indent === indent && top.ordered !== Boolean(ordered)) { finalize(stack.pop()); top = stack[stack.length - 1]; }
        if (!top || top.indent !== indent) { top = { indent, ordered: Boolean(ordered), items: [] }; stack.push(top); }
        if (ordered) top.items.push({ line: index, number: Number(ordered[2]) });
    });
    while (stack.length) finalize(stack.pop());
    return lines.join("\n");
}

/// Renumera só as listas que tocam nas linhas [from, to) e mantém o cursor na mesma linha e coluna.
function finish(lines, from, to, caretLine, caretColumn, endLine = caretLine, endColumn = caretColumn) {
    const { blocks } = analyse(lines);
    let low = Math.max(0, from);
    let high = Math.min(lines.length, to);
    while (low > 0 && LIST.has(blocks[low - 1].kind)) low--;
    while (high < lines.length && LIST.has(blocks[high].kind)) high++;
    if (high > low) lines.splice(low, high - low, ...renumberOrdered(lines.slice(low, high).join("\n")).split("\n"));
    const value = lines.join("\n");
    const at = (line, column) => startOf(lines, line) + Math.min(column, lines[line].length);
    return { value, selectionStart: at(caretLine, caretColumn), selectionEnd: at(endLine, endColumn) };
}

/// Alt+Shift+↑ (direction -1) / ↓ (+1): troca a unidade da seleção com a unidade vizinha.
export function moveBlock({ value, selectionStart, selectionEnd }, direction) {
    const lines = value.split("\n");
    const info = analyse(lines);
    const [firstLine, lastLine] = selectionLines(value, selectionStart, selectionEnd);
    const a = Math.min(unitOf(info, firstLine)[0], unitOf(info, lastLine)[0]);
    const b = Math.max(unitOf(info, firstLine)[1], unitOf(info, lastLine)[1]);
    const bodyRow = info.tables[a]?.role === "body" && b === a + 1;
    let neighbor;
    if (direction < 0) {
        if (a === 0) return null;
        if (bodyRow) { if (info.tables[a - 1]?.role !== "body") return null; neighbor = [a - 1, a]; }
        else {
            const level = LIST.has(info.blocks[a].kind) ? info.blocks[a].indent : 0;
            let t = a - 1;
            while (t > 0 && LIST.has(info.blocks[t].kind) && info.blocks[t].indent > level) t--;
            neighbor = [Math.min(unitOf(info, t, true)[0], t), a];
        }
    } else {
        if (b >= lines.length) return null;
        if (bodyRow) { if (info.tables[b]?.role !== "body" || info.tables[a].last) return null; neighbor = [b, b + 1]; }
        else neighbor = [b, Math.max(unitOf(info, b, true)[1], b + 1)];
    }
    const unit = lines.slice(a, b);
    const other = lines.slice(neighbor[0], neighbor[1]);
    const from = Math.min(a, neighbor[0]);
    const to = Math.max(b, neighbor[1]);
    lines.splice(from, to - from, ...(direction < 0 ? [...unit, ...other] : [...other, ...unit]));
    const shift = direction < 0 ? -other.length : other.length;
    const startColumn = selectionStart - startOf(value.split("\n"), firstLine);
    const endReference = lineOf(value, selectionEnd);
    const endColumn = selectionEnd - startOf(value.split("\n"), endReference);
    return finish(lines, from, to, firstLine + shift, startColumn, endReference + shift, endColumn);
}

/// Ctrl+Shift+D: duplica as linhas tocadas pela seleção, logo abaixo; a cópia fica selecionada (ou o cursor nela).
export function duplicateLines({ value, selectionStart, selectionEnd }) {
    const lines = value.split("\n");
    const [first, last] = selectionLines(value, selectionStart, selectionEnd);
    const copy = lines.slice(first, last + 1);
    lines.splice(last + 1, 0, ...copy);
    const count = copy.length;
    if (selectionStart === selectionEnd) {
        const column = selectionStart - startOf(value.split("\n"), first);
        return finish(lines, first, last + 1 + count, first + count, column);
    }
    return finish(lines, first, last + 1 + count, first + count, 0, last + count, copy[copy.length - 1].length);
}

/// Arrastar e largar: move a unidade da linha `fromLine` para antes da linha `toLine` (lines.length = no fim).
export function moveBlockTo(value, fromLine, toLine) {
    const lines = value.split("\n");
    const info = analyse(lines);
    if (fromLine < 0 || fromLine >= lines.length || toLine < 0 || toLine > lines.length) return null;
    const [a, b] = unitOf(info, fromLine, true);
    if (toLine >= a && toLine <= b) return null;
    const unit = lines.splice(a, b - a);
    const target = toLine > a ? toLine - unit.length : toLine;
    lines.splice(target, 0, ...unit);
    return finish(lines, Math.min(a, target), Math.max(b, target + unit.length), target, 0);
}
