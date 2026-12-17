// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Finding an entry: pure functions over what is already decrypted in the page. Nothing here reads the DOM,
// makes a request or keeps anything, and the password and the notes are never among the fields searched.

/// Como uma letra é comparada: em minúscula e sem acentos latinos ("Café" -> "cafe", "ação" -> "acao"), um ponto
/// de código de cada vez, para que o texto e o termo sejam sempre dobrados da mesma maneira. Só saem as marcas
/// combinantes U+0300-U+036F; os sinais de outras escritas fazem parte das letras. Serve a pesquisa, nunca o que se guarda.
const ACCENT = /[\u0300-\u036f]/g;
const ASCII = /^[\x00-\x7f]*$/;

function foldPoint(point) {
    return point.normalize("NFD").replace(ACCENT, "").toLowerCase();
}

function fold(text) {
    if (ASCII.test(text)) return text.toLowerCase();
    let folded = "";
    for (const point of text) folded += foldPoint(point);
    return folded;
}

/// O termo como é comparado: aparado, sem maiúsculas nem acentos, ou "" quando não há nada a procurar.
export function normalizeTerm(value) {
    return typeof value === "string" ? fold(value.trim()) : "";
}

const contains = (value, term) => typeof value === "string" && fold(value).includes(term);

/// Verdadeiro quando o termo é vazio ou algum dos valores o contém.
export function matchesAny(values, term) {
    return term.length === 0 || values.some(value => contains(value, term));
}

/// Onde o termo ocorre primeiro no texto, como [início, fim) no texto tal como está escrito, ou null. Maiúsculas e
/// acentos não contam. Cada letra dobrada lembra os caracteres de que veio: um "e" decomposto com o acento, uma
/// letra que muda de tamanho ao dobrar e um par substituto são marcados por inteiro e nunca fora de posição.
export function findMatch(text, term) {
    if (typeof text !== "string" || term.length === 0) return null;
    const wanted = fold(term);
    if (wanted.length === 0) return null;
    let folded = "";
    const starts = [];
    const ends = [];
    let position = 0;
    for (const point of text) {
        const piece = foldPoint(point);
        if (piece.length === 0 && ends.length > 0) ends[ends.length - 1] = position + point.length;
        for (let index = 0; index < piece.length; index++) {
            starts.push(position);
            ends.push(position + point.length);
        }
        folded += piece;
        position += point.length;
    }
    const at = folded.indexOf(wanted);
    return at < 0 ? null : [starts[at], ends[at + wanted.length - 1]];
}

/// Os itens que encaixam, o melhor primeiro: um título que começa pelo termo, depois um que o contém, depois os
/// restantes. Dentro de cada grau mantém-se a ordem de entrada, e uma lista ordenada por nome continua ordenada.
export function rank(items, term, { primary, secondary = () => [] }) {
    if (term.length === 0) return [...items];
    const wanted = fold(term);
    const scored = [];
    items.forEach((item, position) => {
        const title = primary(item);
        const folded = typeof title === "string" ? fold(title) : "";
        let score;
        if (folded.startsWith(wanted)) score = 0;
        else if (folded.includes(wanted)) score = 1;
        else if (secondary(item).some(value => contains(value, wanted))) score = 2;
        else return;
        scored.push({ item, score, position });
    });
    return scored.sort((left, right) => left.score - right.score || left.position - right.position).map(entry => entry.item);
}
