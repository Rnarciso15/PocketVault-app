// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Modelo do editor de notas ao vivo: Markdown -> linhas classificadas -> (inlines) -> Markdown.
//
// O texto é a única fonte de verdade. Cada linha guarda o seu texto cru (`raw`) e o terminador que tinha; a
// classificação e os intervalos dos marcadores são só metadados para desenhar. Por isso serialize(parse(md)) === md
// byte a byte, e tudo o que não for suportado ou for ambíguo (HTML, `+ item`, setext, H7+, código
// indentado…) é um parágrafo de texto cru: nunca se perde nem se reescreve conteúdo do utilizador.
//
// Sem DOM, sem rede, sem estado global: testável em Node.

export const MAX_INLINE_LINE = 2000;
const MAX_INLINE_DEPTH = 6;
const MAX_HREF = 2048;
const SAFE_PROTOCOLS = new Set(["http:", "https:", "mailto:"]);

/// Parte o texto em linhas e guarda o terminador de cada uma (CRLF, CR e LF podem aparecer misturados).
export function splitLines(markdown) {
    const text = String(markdown ?? "");
    const lines = [];
    const eols = [];
    const pattern = /\r\n|\r|\n/g;
    let from = 0;
    for (let match = pattern.exec(text); match !== null; match = pattern.exec(text)) {
        lines.push(text.slice(from, match.index));
        eols.push(match[0]);
        from = match.index + match[0].length;
    }
    lines.push(text.slice(from));
    return { lines, eols };
}

export function joinLines(lines, eols) {
    let text = "";
    for (let index = 0; index < lines.length; index++) text += lines[index] + (index < lines.length - 1 ? eols[index] ?? "\n" : "");
    return text;
}

const HEADING = /^( {0,3})(#{1,6})([ \t]+)/;
const HR = /^ {0,3}(?:-{3,}|_{3,}|\*{3,})[ \t]*$/;
const TASK = /^( *)([-*])[ \t]+\[([ xX])\][ \t]+/;
const BULLET = /^( *)([-*])[ \t]+/;
const ORDERED = /^( *)(\d{1,9})\.[ \t]+/;
const QUOTE = /^( {0,3}>[ ]?)((?:>[ ]?)*)/;
const FENCE_OPEN = /^( {0,3})(`{3,}|~{3,})([^`]*)$/;
const FENCE_OPEN_TILDE = /^( {0,3})(~{3,})(.*)$/;
const FENCE_CLOSE = /^ {0,3}(`{3,}|~{3,})[ \t]*$/;

/// Classifica uma linha. `fence` é o estado de cerca aberta antes da linha (null fora de um bloco de código) e a
/// resposta traz o estado para a linha seguinte.
export function classifyLine(raw, fence) {
    if (fence) {
        const close = FENCE_CLOSE.exec(raw);
        if (close && close[1][0] === fence.char && close[1].length >= fence.length)
            return { block: { kind: "fence-close", raw, indent: 0, prefix: raw.length }, fence: null };
        return { block: { kind: "code", raw, indent: 0, prefix: 0 }, fence };
    }
    const open = FENCE_OPEN.exec(raw) ?? FENCE_OPEN_TILDE.exec(raw);
    if (open) {
        const info = open[3].trim();
        const language = info.split(/\s+/)[0].toLowerCase();
        return { block: { kind: "fence", raw, indent: open[1].length, prefix: raw.length, language }, fence: { char: open[2][0], length: open[2].length } };
    }
    return { block: classifyFlat(raw), fence: null };
}

function classifyFlat(raw) {
    if (/^[ \t]*$/.test(raw)) return { kind: "blank", raw, indent: 0, prefix: 0 };
    let match = HEADING.exec(raw);
    if (match) return { kind: "heading", raw, indent: match[1].length, prefix: match[0].length, level: match[2].length };
    if (HR.test(raw)) return { kind: "hr", raw, indent: 0, prefix: raw.length };
    match = TASK.exec(raw);
    if (match) return { kind: "task", raw, indent: match[1].length, prefix: match[0].length, checked: match[3] !== " ", markerLength: match[1].length + match[2].length + 1 };
    match = BULLET.exec(raw);
    if (match) return { kind: "bullet", raw, indent: match[1].length, prefix: match[0].length };
    match = ORDERED.exec(raw);
    if (match) return { kind: "ordered", raw, indent: match[1].length, prefix: match[0].length, number: Number(match[2]) };
    match = QUOTE.exec(raw);
    if (match) return { kind: "quote", raw, indent: 0, prefix: match[0].length, depth: 1 + match[2].replace(/[ ]/g, "").length };
    return { kind: "paragraph", raw, indent: 0, prefix: 0 };
}

/// Markdown -> { blocks, eols }. Uma linha = um bloco (as cercas de código ficam em várias linhas consecutivas).
export function parseDocument(markdown) {
    const { lines, eols } = splitLines(markdown);
    const blocks = new Array(lines.length);
    let fence = null;
    for (let index = 0; index < lines.length; index++) {
        const result = classifyLine(lines[index], fence);
        blocks[index] = result.block;
        fence = result.fence;
    }
    return { blocks, eols };
}

export function serializeDocument(document) {
    let text = "";
    const { blocks, eols } = document;
    for (let index = 0; index < blocks.length; index++) text += blocks[index].raw + (index < blocks.length - 1 ? eols[index] ?? "\n" : "");
    return text;
}

/// Só http, https e mailto, sem credenciais nem espaços; tudo o resto (javascript:, data:, file:, relativo…) é recusado.
export function safeHref(value) {
    if (typeof value !== "string") return null;
    const candidate = value.trim();
    if (candidate.length === 0 || candidate.length > MAX_HREF || candidate !== value || /[\s\u0000-\u001f]/.test(candidate)) return null;
    try {
        const url = new URL(candidate);
        if (!SAFE_PROTOCOLS.has(url.protocol) || url.username || url.password) return null;
        if (url.protocol !== "mailto:" && url.host === "") return null;
        return url.href;
    } catch { return null; }
}

const isSpace = char => char === undefined || /\s/.test(char);
const isWordChar = char => char !== undefined && /[\p{L}\p{N}]/u.test(char);

function runLength(text, at, limit, char) {
    let end = at;
    while (end < limit && text[end] === char) end++;
    return end - at;
}

/// Procura o fecho de um troço de código (mesmo número de crases) a partir de `from`; devolve o índice ou -1.
function findCodeClose(text, from, limit, ticks) {
    let at = from;
    while (at < limit) {
        if (text[at] !== "`") { at++; continue; }
        const run = runLength(text, at, limit, "`");
        if (run === ticks) return at;
        at += run;
    }
    return -1;
}

function findEmphasisClose(text, from, limit, char, size) {
    let at = from;
    while (at < limit) {
        const current = text[at];
        if (current === "\\") { at += 2; continue; }
        if (current === "`") {
            const run = runLength(text, at, limit, "`");
            const close = findCodeClose(text, at + run, limit, run);
            at = close < 0 ? at + run : close + run;
            continue;
        }
        if (current !== char) { at++; continue; }
        const run = runLength(text, at, limit, char);
        if (run === size && !isSpace(text[at - 1]) && at > from
            && (char !== "_" || !isWordChar(text[at + run]))) return at;
        at += run;
    }
    return -1;
}

function matchBracket(text, open, limit) {
    let depth = 0;
    for (let at = open; at < limit; at++) {
        const char = text[at];
        if (char === "\\") { at++; continue; }
        if (char === "[") depth++;
        else if (char === "]" && --depth === 0) return at;
    }
    return -1;
}

function matchParenthesis(text, open, limit) {
    let depth = 0;
    for (let at = open; at < limit; at++) {
        const char = text[at];
        if (char === "\\") { at++; continue; }
        if (char === "(") depth++;
        else if (char === ")" && --depth === 0) return at;
    }
    return -1;
}

function parseRange(text, from, to, depth, allowLinks, out) {
    let at = from;
    let textStart = from;
    const flush = end => { if (end > textStart) out.push({ t: "text", s: textStart, e: end }); };
    const emit = node => { flush(node.s); out.push(node); at = textStart = node.e; };
    while (at < to) {
        const char = text[at];
        if (char === "\\") { at += 2; continue; }
        if (char === "`") {
            const ticks = runLength(text, at, to, "`");
            const close = findCodeClose(text, at + ticks, to, ticks);
            if (close > at + ticks) { emit({ t: "code", s: at, e: close + ticks, open: [at, at + ticks], close: [close, close + ticks] }); continue; }
            at += ticks;
            continue;
        }
        if (char === "[" && allowLinks && depth < MAX_INLINE_DEPTH && text[at - 1] !== "!") {
            const bracket = matchBracket(text, at, to);
            if (bracket > at + 1 && text[bracket + 1] === "(") {
                const parenthesis = matchParenthesis(text, bracket + 1, to);
                const href = parenthesis > bracket + 2 ? safeHref(text.slice(bracket + 2, parenthesis)) : null;
                if (href) {
                    const children = [];
                    parseRange(text, at + 1, bracket, depth + 1, false, children);
                    emit({ t: "link", s: at, e: parenthesis + 1, open: [at, at + 1], close: [bracket, parenthesis + 1], href, children });
                    continue;
                }
            }
            at++;
            continue;
        }
        if ((char === "*" || char === "_" || char === "~") && depth < MAX_INLINE_DEPTH) {
            const run = runLength(text, at, to, char);
            const node = emphasisAt(text, at, to, char, run, depth, allowLinks);
            if (node) { emit(node); continue; }
            at += run;
            continue;
        }
        at++;
    }
    flush(to);
}

function emphasisAt(text, at, to, char, run, depth, allowLinks) {
    if (isSpace(text[at + run])) return null;
    if (char === "_" && isWordChar(text[at - 1])) return null;
    if (char === "~") {
        if (run !== 2) return null;
        const close = findEmphasisClose(text, at + 2, to, "~", 2);
        if (close < 0) return null;
        const children = [];
        parseRange(text, at + 2, close, depth + 1, allowLinks, children);
        return { t: "del", s: at, e: close + 2, open: [at, at + 2], close: [close, close + 2], children };
    }
    for (let size = Math.min(run, 3); size >= 1; size--) {
        const close = findEmphasisClose(text, at + size, to, char, size);
        if (close < 0) continue;
        const make = (t, s, e, width) => ({ t, s, e, open: [s, s + width], close: [e - width, e] });
        if (size === 3) {
            const strong = make("strong", at + 1, close + 2, 2);
            strong.children = [];
            parseRange(text, at + 3, close, depth + 2, allowLinks, strong.children);
            const em = make("em", at, close + 3, 1);
            em.children = [strong];
            return em;
        }
        const node = make(size === 2 ? "strong" : "em", at, close + size, size);
        node.children = [];
        parseRange(text, at + size, close, depth + 1, allowLinks, node.children);
        return node;
    }
    return null;
}

/// Nós em linha de `raw[from..to)`: { t: "text" | "strong" | "em" | "del" | "code" | "link", s, e, open?, close?, children?, href? }.
/// Os intervalos são índices da linha; os marcadores (`open`/`close`) são texto real da linha. Cobrem sempre o
/// intervalo todo, sem lacunas. Linhas acima de MAX_INLINE_LINE ficam como um único nó de texto.
export function parseInlines(raw, from = 0, to = raw.length) {
    const out = [];
    if (to <= from) return out;
    if (raw.length > MAX_INLINE_LINE) return [{ t: "text", s: from, e: to }];
    parseRange(raw, from, to, 0, true, out);
    return out;
}
