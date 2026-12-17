// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Operações puras de edição de Markdown para o editor de notas ao vivo.
//
// Cada função recebe um estado { value, selectionStart, selectionEnd } e devolve outro (ou null quando a operação não
// se aplica e o evento deve seguir o comportamento normal do browser). O texto é o Markdown em si (quebras `\n`);
// nada aqui toca em DOM, em rede ou em armazenamento, e nunca se lê HTML: tudo é texto simples. Os marcadores que
// não reconhecemos ficam exatamente como estão.
import { classifyLine, parseDocument, safeHref, serializeDocument } from "./markdown-model.js";

const MAX_INDENT = 12;
const WORD_BEFORE = /[\p{L}\p{N}_]*$/u;
const WORD_AFTER = /^[\p{L}\p{N}_]*/u;
const state = (value, selectionStart, selectionEnd = selectionStart) => ({ value, selectionStart, selectionEnd });

function lineStartOf(value, at) { return at <= 0 ? 0 : value.lastIndexOf("\n", at - 1) + 1; }
function lineEndOf(value, at) { const index = value.indexOf("\n", at); return index < 0 ? value.length : index; }
const isBlank = line => /^\s*$/.test(line);

/// Intervalo de linhas tocado por uma seleção: uma seleção que acaba logo a seguir a uma quebra não conta a linha seguinte.
function lineRange(value, start, end) {
    const reference = end > start && value[end - 1] === "\n" ? end - 1 : end;
    return { first: lineStartOf(value, start), last: lineEndOf(value, reference) };
}

// --- Em linha -----------------------------------------------------------------------------------------------------

function analyzeCore(value, start, end, marker) {
    const size = marker.length;
    const star = marker[0] === "*";
    let coreStart = start;
    let coreEnd = end;
    if (star) {
        while (coreStart < coreEnd && value[coreStart] === "*") coreStart++;
        while (coreEnd > coreStart && value[coreEnd - 1] === "*") coreEnd--;
        if (coreStart >= coreEnd) { coreStart = start; coreEnd = end; }
    } else if (end - start >= size * 2 && value.startsWith(marker, start) && value.slice(end - size, end) === marker) {
        coreStart += size;
        coreEnd -= size;
    }
    let present;
    if (star) {
        let before = 0;
        while (value[coreStart - 1 - before] === "*") before++;
        let after = 0;
        while (value[coreEnd + after] === "*") after++;
        const matched = Math.min(before, after);
        present = size === 2 ? matched >= 2 : matched === 1 || matched === 3;
    } else present = value.slice(coreStart - size, coreStart) === marker && value.slice(coreEnd, coreEnd + size) === marker;
    return { coreStart, coreEnd, present };
}

function applyCore(value, analysis, marker) {
    const { coreStart, coreEnd, present } = analysis;
    const size = marker.length;
    if (present) return { value: value.slice(0, coreStart - size) + value.slice(coreStart, coreEnd) + value.slice(coreEnd + size), start: coreStart - size, end: coreEnd - size, delta: -2 * size };
    return { value: value.slice(0, coreStart) + marker + value.slice(coreStart, coreEnd) + marker + value.slice(coreEnd), start: coreStart + size, end: coreEnd + size, delta: 2 * size };
}

function trimmedRange(value, start, end) {
    let from = start;
    let to = end;
    while (from < to && /\s/.test(value[from])) from++;
    while (to > from && /\s/.test(value[to - 1])) to--;
    return [from, to];
}

function inlineLines(value, start, end) {
    const ranges = [];
    let at = lineStartOf(value, start);
    while (at <= end) {
        const lineEnd = lineEndOf(value, at);
        const [from, to] = trimmedRange(value, Math.max(at, start), Math.min(lineEnd, end));
        if (to > from) ranges.push([from, to]);
        if (lineEnd >= value.length) break;
        at = lineEnd + 1;
    }
    return ranges;
}

/// Alterna `marker` (`**`, `*`, `~~` ou `` ` ``) sobre a seleção, as linhas da seleção ou a palavra sob o cursor.
export function toggleInline({ value, selectionStart: start, selectionEnd: end }, marker) {
    if (start === end) {
        const lineStart = lineStartOf(value, start);
        const before = WORD_BEFORE.exec(value.slice(lineStart, start))[0].length;
        const after = WORD_AFTER.exec(value.slice(start, lineEndOf(value, start)))[0].length;
        const result = applyCore(value, analyzeCore(value, start - before, start + after, marker), marker);
        const caret = Math.min(Math.max(start + (result.delta > 0 ? marker.length : -marker.length), result.start), result.end);
        return state(result.value, caret);
    }
    const ranges = inlineLines(value, start, end);
    if (ranges.length === 0) return state(value, start, end);
    const analyses = ranges.map(([from, to]) => analyzeCore(value, from, to, marker));
    const unwrap = analyses.every(item => item.present);
    let text = value;
    const results = [];
    for (let index = analyses.length - 1; index >= 0; index--) {
        if (!unwrap && analyses[index].present) { results[index] = { start: analyses[index].coreStart, end: analyses[index].coreEnd, delta: 0 }; continue; }
        const applied = applyCore(text, analyses[index], marker);
        text = applied.value;
        results[index] = applied;
    }
    const earlier = results.slice(0, -1).reduce((sum, item) => sum + item.delta, 0);
    return state(text, results[0].start, results[results.length - 1].end + earlier);
}

export function isInlineActive({ value, selectionStart: start, selectionEnd: end }, marker) {
    if (start === end) {
        const lineStart = lineStartOf(value, start);
        const before = WORD_BEFORE.exec(value.slice(lineStart, start))[0].length;
        const after = WORD_AFTER.exec(value.slice(start, lineEndOf(value, start)))[0].length;
        return analyzeCore(value, start - before, start + after, marker).present;
    }
    const ranges = inlineLines(value, start, end);
    return ranges.length > 0 && ranges.every(([from, to]) => analyzeCore(value, from, to, marker).present);
}

// --- Blocos -------------------------------------------------------------------------------------------------------

function parseLine(line) {
    const quoted = /^((?: {0,3}>[ ]?)+)/.exec(line);
    const quote = quoted ? quoted[1] : "";
    const rest = line.slice(quote.length);
    let match = /^( {0,3})(#{1,6})[ \t]+/.exec(rest);
    if (match) return { quote, kind: "heading", level: match[2].length, indent: "", marker: match[0], content: rest.slice(match[0].length) };
    match = /^( *)([-*])[ \t]+\[([ xX])\][ \t]+/.exec(rest);
    if (match) return { quote, kind: "task", indent: match[1], marker: match[0].slice(match[1].length), checked: match[3] !== " ", content: rest.slice(match[0].length) };
    match = /^( *)([-*])[ \t]+/.exec(rest);
    if (match) return { quote, kind: "bullet", indent: match[1], marker: match[0].slice(match[1].length), content: rest.slice(match[0].length) };
    match = /^( *)(\d{1,9})\.[ \t]+/.exec(rest);
    if (match) return { quote, kind: "ordered", number: Number(match[2]), indent: match[1], marker: match[0].slice(match[1].length), content: rest.slice(match[0].length) };
    return { quote, kind: "text", indent: "", marker: "", content: rest };
}

const compose = parsed => parsed.quote + parsed.indent + parsed.marker + parsed.content;
const isListKind = kind => kind === "task" || kind === "bullet" || kind === "ordered";
const unitOf = kind => (kind === "ordered" ? 3 : 2);

/// Estado de cerca de código antes do início de uma linha (percorre o texto uma vez).
function fenceBefore(value, lineStart) {
    let fence = null;
    let at = 0;
    while (at < lineStart) {
        const end = lineEndOf(value, at);
        fence = classifyLine(value.slice(at, end), fence).fence;
        at = end + 1;
    }
    return fence;
}

/// As linhas [first, last) do texto, cada uma com a sua classificação (para saltar código).
function linesWithKinds(value, first, last) {
    let fence = fenceBefore(value, first);
    const lines = value.slice(first, last).split("\n");
    return lines.map(line => {
        const result = classifyLine(line, fence);
        fence = result.fence;
        return { line, kind: result.block.kind };
    });
}

const isCodeKind = kind => kind === "code" || kind === "fence" || kind === "fence-close";

/// Reescreve as linhas elegíveis (não vazias e fora de código; uma única linha vazia também conta) e calcula a seleção.
function rewriteLines({ value, selectionStart: start, selectionEnd: end }, build) {
    const { first, last } = lineRange(value, start, end);
    const entries = linesWithKinds(value, first, last);
    const single = entries.length === 1;
    const eligible = entries.map(entry => !isCodeKind(entry.kind) && (single || !isBlank(entry.line)));
    const next = build(entries.map(entry => entry.line), eligible);
    if (!next) return null;
    const text = next.join("\n");
    const result = value.slice(0, first) + text + value.slice(last);
    if (single) {
        const prefixOf = line => line.length - parseLine(line).content.length;
        const oldLine = entries[0].line;
        const oldPrefix = prefixOf(oldLine);
        const newPrefix = prefixOf(next[0]);
        const map = position => {
            const offset = position - first;
            return first + (offset >= oldPrefix ? offset - oldPrefix + newPrefix : newPrefix);
        };
        return state(result, Math.min(map(start), first + text.length), Math.min(map(end), first + text.length));
    }
    return state(result, first, first + text.length);
}

function stripToContent(parsed) {
    return parsed.kind === "text" ? parsed.content.replace(/^ +/, "") : parsed.content;
}

/// Título de nível 1 a 6: aplica a todas as linhas, troca de nível ou remove se todas já tinham esse nível.
export function setHeading(current, level) {
    return rewriteLines(current, (lines, eligible) => {
        const parsed = lines.map(line => parseLine(line));
        const targets = parsed.filter((_, index) => eligible[index]);
        if (targets.length === 0) return null;
        const remove = targets.every(item => item.kind === "heading" && item.level === level);
        return lines.map((line, index) => {
            if (!eligible[index]) return line;
            const item = parsed[index];
            return item.quote + (remove ? "" : `${"#".repeat(level)} `) + stripToContent(item);
        });
    });
}

/// Lista com pontos, numerada, de tarefas ou citação.
export function toggleBlock(current, kind) {
    return rewriteLines(current, (lines, eligible) => {
        const parsed = lines.map(line => parseLine(line));
        const targets = parsed.filter((_, index) => eligible[index]);
        if (targets.length === 0) return null;
        if (kind === "quote") {
            const remove = targets.every(item => item.quote !== "");
            return lines.map((line, index) => {
                if (!eligible[index]) return line;
                if (!remove) return parsed[index].quote ? line : `> ${line}`;
                const item = parsed[index];
                return item.quote.replace(/^ {0,3}>[ ]?/, "") + line.slice(item.quote.length);
            });
        }
        const remove = targets.every(item => item.kind === kind);
        const counters = new Map();
        return lines.map((line, index) => {
            if (!eligible[index]) return line;
            const item = parsed[index];
            if (remove) return item.quote + stripToContent(item);
            const indent = isListKind(item.kind) ? item.indent : "";
            for (const key of [...counters.keys()]) if (key > indent.length) counters.delete(key);
            const marker = kind === "bullet" ? "- " : kind === "task" ? "- [ ] " : `${(counters.set(indent.length, (counters.get(indent.length) ?? 0) + 1), counters.get(indent.length))}. `;
            return item.quote + indent + marker + stripToContent(item);
        });
    });
}

/// O que a barra deve mostrar como ativo na seleção atual.
export function blockStateAt({ value, selectionStart: start, selectionEnd: end }) {
    const { first, last } = lineRange(value, start, end);
    const entries = linesWithKinds(value, first, last);
    const single = entries.length === 1;
    const parsed = entries.filter(entry => !isCodeKind(entry.kind) && (single || !isBlank(entry.line))).map(entry => parseLine(entry.line));
    if (parsed.length === 0) return { heading: 0, list: null, quote: false };
    const same = (pick, none) => (parsed.every(item => pick(item) === pick(parsed[0])) ? pick(parsed[0]) : none);
    return {
        heading: same(item => (item.kind === "heading" ? item.level : 0), 0),
        list: same(item => (isListKind(item.kind) ? item.kind : null), null),
        quote: parsed.every(item => item.quote !== "")
    };
}

// --- Enter ---------------------------------------------------------------------------------------------------------

function renumber(value, from, quote, indentLength, startNumber) {
    let result = value.slice(0, from);
    let at = from;
    let number = startNumber;
    while (at <= value.length) {
        const end = lineEndOf(value, at);
        const line = value.slice(at, end);
        const match = /^((?: {0,3}>[ ]?)*)( *)(\d{1,9})\.(?=[ \t])/.exec(line);
        if (!match || match[1] !== quote || match[2].length < indentLength) { result += value.slice(at); return result; }
        if (match[2].length === indentLength) {
            number++;
            result += `${match[1]}${match[2]}${number}.${line.slice(match[0].length)}`;
        } else result += line;
        if (end >= value.length) return result;
        result += "\n";
        at = end + 1;
    }
    return result + value.slice(at);
}

function plainNewline(value, at) { return state(value.slice(0, at) + "\n" + value.slice(at), at + 1); }

/// Enter: continua listas e citações, termina-as num item vazio, cria o bloco de código numa cerca de abertura.
export function smartEnter({ value: original, selectionStart: start, selectionEnd: end }) {
    const value = original.slice(0, start) + original.slice(end);
    const caret = start;
    const lineStart = lineStartOf(value, caret);
    const lineEnd = lineEndOf(value, caret);
    const line = value.slice(lineStart, lineEnd);
    const fence = fenceBefore(value, lineStart);
    const block = classifyLine(line, fence);
    if (block.block.kind === "code" || block.block.kind === "fence-close") return plainNewline(value, caret);
    if (block.block.kind === "fence") {
        if (caret !== lineEnd) return plainNewline(value, caret);
        let after = block.fence;
        let at = lineEnd + 1;
        while (after && at <= value.length) {
            const end = lineEndOf(value, at);
            after = classifyLine(value.slice(at, end), after).fence;
            at = end + 1;
        }
        if (!after) return plainNewline(value, caret);
        const marker = block.fence.char.repeat(block.fence.length);
        return state(value.slice(0, caret) + "\n\n" + marker + value.slice(caret), caret + 1);
    }
    const parsed = parseLine(line);
    const prefixLength = parsed.quote.length + parsed.indent.length + parsed.marker.length;
    const continues = (isListKind(parsed.kind) || parsed.quote !== "") && parsed.kind !== "heading";
    if (!continues || caret - lineStart < prefixLength) return plainNewline(value, caret);
    if (isBlank(line.slice(prefixLength)) && caret === lineEnd) {
        let replacement;
        if (isListKind(parsed.kind) && parsed.indent.length > 0) replacement = parsed.quote + parsed.indent.slice(Math.min(parsed.indent.length, unitOf(parsed.kind))) + parsed.marker;
        else replacement = isListKind(parsed.kind) ? parsed.quote : "";
        return state(value.slice(0, lineStart) + replacement + value.slice(lineEnd), lineStart + replacement.length);
    }
    let marker = parsed.marker;
    if (parsed.kind === "task") marker = marker.replace(/\[[xX]\]/, "[ ]");
    else if (parsed.kind === "ordered") marker = marker.replace(/^\d+/, String(parsed.number + 1));
    const prefix = parsed.quote + parsed.indent + marker;
    let next = value.slice(0, caret) + "\n" + prefix + value.slice(caret);
    const newCaret = caret + 1 + prefix.length;
    if (parsed.kind === "ordered") {
        const newLineEnd = lineEndOf(next, newCaret);
        if (newLineEnd < next.length) next = renumber(next, newLineEnd + 1, parsed.quote, parsed.indent.length, parsed.number + 1);
    }
    return state(next, newCaret);
}

// --- Tab -----------------------------------------------------------------------------------------------------------

/// Tab/Shift+Tab: só atua em itens de lista; fora deles devolve null para o foco continuar a andar (WCAG 2.1.2).
export function indentLines({ value, selectionStart: start, selectionEnd: end }, outdent) {
    const { first, last } = lineRange(value, start, end);
    const entries = linesWithKinds(value, first, last);
    const edits = [];
    let offset = first;
    for (const entry of entries) {
        const parsed = parseLine(entry.line);
        if (!isCodeKind(entry.kind) && isListKind(parsed.kind)) {
            const unit = unitOf(parsed.kind);
            const point = offset + parsed.quote.length;
            if (outdent) {
                const remove = Math.min(parsed.indent.length, unit);
                if (remove > 0) edits.push({ point, delta: -remove });
            } else {
                if (parsed.indent.length + unit > MAX_INDENT) return null;
                edits.push({ point, delta: unit });
            }
        }
        offset += entry.line.length + 1;
    }
    if (edits.length === 0) return null;
    let text = value;
    for (let index = edits.length - 1; index >= 0; index--) {
        const { point, delta } = edits[index];
        text = delta > 0 ? text.slice(0, point) + " ".repeat(delta) + text.slice(point) : text.slice(0, point) + text.slice(point - delta);
    }
    const map = position => edits.reduce((shifted, { point, delta }) => {
        if (delta > 0) return position > point ? shifted + delta : shifted;
        if (position >= point - delta) return shifted + delta;
        return position > point ? shifted - (position - point) : shifted;
    }, position);
    return state(text, map(start), map(end));
}

/// Backspace logo a seguir ao marcador do bloco: remove o marcador todo (ou sobe um nível numa lista aninhada).
export function deleteMarkerBackspace({ value, selectionStart: start, selectionEnd: end }) {
    if (start !== end) return null;
    const lineStart = lineStartOf(value, start);
    const line = value.slice(lineStart, lineEndOf(value, start));
    if (isCodeKind(classifyLine(line, fenceBefore(value, lineStart)).block.kind)) return null;
    const parsed = parseLine(line);
    const quoteOnly = parsed.kind === "text" && parsed.quote !== "";
    if (parsed.kind === "text" && !quoteOnly) return null;
    const prefixLength = parsed.quote.length + parsed.indent.length + parsed.marker.length;
    if (start - lineStart !== prefixLength) return null;
    let from = lineStart + parsed.quote.length;
    let to = start;
    if (quoteOnly) from = lineStart;
    else if (isListKind(parsed.kind) && parsed.indent.length > 0) { to = from + Math.min(parsed.indent.length, unitOf(parsed.kind)); }
    return state(value.slice(0, from) + value.slice(to), from + (isListKind(parsed.kind) && parsed.indent.length > 0 ? parsed.indent.length - Math.min(parsed.indent.length, unitOf(parsed.kind)) + parsed.marker.length : 0));
}

// --- Colar e inserir -----------------------------------------------------------------------------------------------

/// Colar: sempre texto simples. Um URL seguro sobre texto selecionado numa linha só cria `[texto](url)`.
export function pasteText({ value, selectionStart: start, selectionEnd: end }, pasted) {
    const text = String(pasted ?? "").replace(/\r\n|\r/g, "\n");
    const candidate = text.trim();
    const selected = value.slice(start, end);
    if (start !== end && !selected.includes("\n") && !/\s/.test(candidate) && safeHref(candidate)) {
        const link = `[${selected}](${candidate})`;
        return state(value.slice(0, start) + link + value.slice(end), start + link.length);
    }
    return state(value.slice(0, start) + text + value.slice(end), start + text.length);
}

export function insertCodeBlock({ value, selectionStart: start, selectionEnd: end }, language) {
    const tag = /^[\w#+.-]{1,24}$/.test(language ?? "") ? language : "text";
    const selected = value.slice(start, end);
    const longest = Math.max(0, ...(selected.match(/`+/g) ?? []).map(run => run.length));
    const fence = "`".repeat(Math.max(3, longest + 1));
    const lead = start > 0 && value[start - 1] !== "\n" ? "\n" : "";
    const trail = end < value.length && value[end] !== "\n" ? "\n" : "";
    const head = `${lead}${fence}${tag}\n`;
    const text = head + selected + `\n${fence}${trail}`;
    const from = start + head.length;
    return state(value.slice(0, start) + text + value.slice(end), from, from + selected.length);
}

export function insertRule({ value, selectionStart: start, selectionEnd: end }) {
    const before = value.slice(0, start);
    const after = value.slice(end);
    const newline = before !== "" && !before.endsWith("\n");
    const previous = (newline ? before : before.slice(0, -1)).split("\n").pop();
    const lead = before === "" ? "" : (newline ? "\n" : "") + (isBlank(previous) ? "" : "\n");
    const text = `${lead}---\n`;
    return state(before + text + after, start + text.length);
}

export function insertLink({ value, selectionStart: start, selectionEnd: end }) {
    const lineStart = lineStartOf(value, start);
    const line = value.slice(lineStart, lineEndOf(value, start));
    for (const match of line.matchAll(/\[([^\][]*)\]\(([^()\s]*)\)/g)) {
        const from = lineStart + match.index;
        const to = from + match[0].length;
        if (start >= from && end <= to && safeHref(match[2])) {
            const labelStart = from + 1;
            const shift = position => Math.min(Math.max(position - 1, from), from + match[1].length);
            return state(value.slice(0, from) + match[1] + value.slice(to), shift(Math.max(start, labelStart)), shift(Math.min(end, labelStart + match[1].length)));
        }
    }
    const selected = value.slice(start, end);
    if (selected === "") {
        const text = "[texto](https://)";
        return state(value.slice(0, start) + text + value.slice(end), start + 1, start + 6);
    }
    if (!/\s/.test(selected.trim()) && safeHref(selected.trim())) {
        const text = `[ligação](${selected.trim()})`;
        return state(value.slice(0, start) + text + value.slice(end), start + 1, start + 8);
    }
    const text = `[${selected}](https://)`;
    const urlStart = start + selected.length + 3;
    return state(value.slice(0, start) + text + value.slice(end), urlStart, urlStart + 8);
}

/// Alterna `[ ]`/`[x]` da tarefa na linha `lineIndex` (as mesmas linhas que o modelo conta). Null se a linha não for tarefa.
export function toggleTaskAt(value, lineIndex) {
    const document = parseDocument(value);
    const block = document.blocks[lineIndex];
    if (!block || block.kind !== "task") return null;
    const marker = /^( *[-*][ \t]+\[)([ xX])(\])/.exec(block.raw);
    if (!marker) return null;
    document.blocks[lineIndex] = { ...block, raw: marker[1] + (marker[2] === " " ? "x" : " ") + marker[3] + block.raw.slice(marker[0].length) };
    return serializeDocument(document);
}

/// Regra de entrada: «[] » ou «[ ] » no início da linha passa a tarefa.
export function applyInputRules({ value, selectionStart: start, selectionEnd: end }) {
    if (start !== end) return null;
    const lineStart = lineStartOf(value, start);
    const match = /^( *)\[ ?\] $/.exec(value.slice(lineStart, start));
    if (!match || classifyLine(value.slice(lineStart, lineEndOf(value, start)), fenceBefore(value, lineStart)).block.kind === "code") return null;
    const replacement = `${match[1]}- [ ] `;
    return state(value.slice(0, lineStart) + replacement + value.slice(start), lineStart + replacement.length);
}
