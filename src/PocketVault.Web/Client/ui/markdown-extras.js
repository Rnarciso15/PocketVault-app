// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Extras do editor de notas: edição de ligações por diálogo e aspas/travessões tipográficos opcionais.
// Funções puras sobre { value, selectionStart, selectionEnd }; sem DOM.
import { classifyLine, safeHref } from "./markdown-model.js";

const state = (value, selectionStart, selectionEnd = selectionStart) => ({ value, selectionStart, selectionEnd });
const lineStartOf = (value, at) => (at <= 0 ? 0 : value.lastIndexOf("\n", at - 1) + 1);
const lineEndOf = (value, at) => { const index = value.indexOf("\n", at); return index < 0 ? value.length : index; };

/// URL escrito no diálogo -> URL seguro (http, https, mailto) ou null. Sem esquema assume https; um endereço de correio vira mailto.
export function normalizeLinkUrl(input) {
    const value = String(input ?? "").trim();
    if (value === "" || /\s/.test(value)) return null;
    if (/^[a-z][a-z0-9+.-]*:/i.test(value)) return safeHref(value);
    if (/^[^@/]+@[^@/]+\.[^@/]+$/.test(value)) return safeHref(`mailto:${value}`);
    return safeHref(`https://${value}`);
}

/// A ligação sob o cursor ({ from, to, text, url }) ou, sem ligação, a seleção com URL vazio.
export function linkAt({ value, selectionStart: start, selectionEnd: end }) {
    const lineStart = lineStartOf(value, start);
    const line = value.slice(lineStart, lineEndOf(value, start));
    for (const match of line.matchAll(/\[((?:\\.|[^\][\\])*)\]\(([^()\s]*)\)/g)) {
        const from = lineStart + match.index;
        const to = from + match[0].length;
        if (start >= from && end <= to && safeHref(match[2])) return { from, to, text: match[1].replace(/\\([[\]])/g, "$1"), url: match[2] };
    }
    const selected = value.slice(start, end);
    return { from: start, to: end, text: selected.includes("\n") ? "" : selected, url: "" };
}

/// Aplica o diálogo: URL vazio remove a ligação (fica o texto); senão escreve `[texto](url)`. Um único estado novo.
export function applyLinkEdit({ value }, target, text, url) {
    const label = String(text ?? "").replace(/\r\n?|\n/g, " ");
    if (!url) {
        const next = value.slice(0, target.from) + label + value.slice(target.to);
        return state(next, target.from, target.from + label.length);
    }
    const escaped = (label || url).replace(/([[\]])/g, "\\$1");
    const link = `[${escaped}](${url})`;
    return state(value.slice(0, target.from) + link + value.slice(target.to), target.from + link.length);
}

const OPENERS = /[\s([{«“‘—–-]/;

/// Depois de escrever `data` (já inserido antes do cursor): aspas retas -> curvas e « -- » -> « — ». Null se nada muda.
/// Só é chamada com a definição ligada (desligada por omissão: o texto guardado não muda sem o utilizador pedir).
export function smartTypography({ value, selectionStart: caret, selectionEnd }, data) {
    if (caret !== selectionEnd || (data !== "\"" && data !== "'" && data !== " ")) return null;
    const lineStart = lineStartOf(value, caret);
    const before = value.slice(lineStart, caret);
    // Nunca em código: bloco cercado (estado de cerca até à linha) ou código em linha aberto (número ímpar de crases).
    let fence = null;
    for (let at = 0; at < lineStart;) { const end = lineEndOf(value, at); fence = classifyLine(value.slice(at, end), fence).fence; at = end + 1; }
    if (fence || /^ {0,3}(?:```|~~~)/.test(before) || ((before.match(/`/g) ?? []).length % 2 === 1)) return null;
    if (data === " ") {
        if (!/\S -- $/.test(before)) return null;
        return state(value.slice(0, caret - 3) + "— " + value.slice(caret), caret - 1);
    }
    const previous = before.length >= 2 ? before[before.length - 2] : undefined;
    const opening = previous === undefined || OPENERS.test(previous);
    const glyph = data === "\"" ? (opening ? "“" : "”") : (opening ? "‘" : "’");
    return state(value.slice(0, caret - 1) + glyph + value.slice(caret), caret);
}
