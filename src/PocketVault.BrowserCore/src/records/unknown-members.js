// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// ADR-0062, Fase 0: preservação de membros desconhecidos do payload de uma entrada.
//
// Um cliente que lê uma entrada escrita por uma versão futura não conhece alguns membros do JSON. Se os
// descartasse ao regravar, apagaria em silêncio informação do utilizador (ex.: um ícone). Por isso estes
// membros são guardados como TEXTO BRUTO (sem os reinterpretar: um inteiro grande ou `1.10` não mudam) e
// voltam a ser escritos depois de `pad`, como o System.Text.Json escreve os dados de extensão.
//
// Nada aqui valida o significado dos membros: só garante que cabem nos limites e que são JSON bem formado.
// Quando não é seguro preservá-los (demasiados, grandes, profundos, chaves repetidas ou um `minWriter`
// superior ao suportado), o membro marca-se `blocked`: a entrada continua legível, mas não pode ser regravada.

export const SUPPORTED_MIN_WRITER = 1;
export const UNKNOWN_MEMBER_LIMITS = Object.freeze({ members: 16, bytes: 128 * 1024, depth: 16 });

const KNOWN_NAMES = new Set(["id", "name", "username", "password", "url", "notes", "category", "tags", "isFavorite", "pad"]);
const encoder = new TextEncoder();

export class EntryNotPreservableError extends Error {
    constructor() {
        super("This vault entry contains data from a newer version that cannot be preserved; it was not changed.");
        this.name = "EntryNotPreservableError";
    }
}

function isWhitespace(code) { return code === 0x20 || code === 0x09 || code === 0x0a || code === 0x0d; }

// O texto já passou por JSON.parse, logo é um objeto bem formado: o varrimento só procura onde cada membro
// de topo começa e acaba, respeitando cadeias de caracteres, escapes e aninhamento.
function scanTopLevelMembers(text) {
    const members = [];
    let i = 0;
    const skip = () => { while (i < text.length && isWhitespace(text.charCodeAt(i))) { i++; } };
    const scanString = () => {
        const start = i;
        i++;
        while (i < text.length) {
            const c = text[i];
            if (c === "\\") { i += 2; continue; }
            i++;
            if (c === '"') { break; }
        }
        return text.slice(start, i);
    };

    skip();
    if (text[i] !== "{") { return null; }
    i++;
    for (;;) {
        skip();
        if (text[i] === "}") { break; }
        if (text[i] === ",") { i++; continue; }
        const keyRaw = scanString();
        skip();
        i++; // ':'
        skip();
        const valueStart = i;
        let depth = 0;
        let maxDepth = 0;
        for (;;) {
            const c = text[i];
            if (c === '"') { scanString(); }
            else if (c === "{" || c === "[") { depth++; maxDepth = Math.max(maxDepth, depth); i++; }
            else if (c === "}" || c === "]") {
                if (depth === 0) { break; }
                depth--; i++;
            }
            else if (c === "," && depth === 0) { break; }
            else { i++; }
            if (i >= text.length) { break; }
        }
        let end = i;
        while (end > valueStart && isWhitespace(text.charCodeAt(end - 1))) { end--; }
        members.push({ keyRaw, key: JSON.parse(keyRaw), raw: text.slice(valueStart, end), depth: maxDepth });
    }
    return members;
}

// Devolve null quando não há membros desconhecidos (o caso normal: o payload fica byte a byte como sempre).
export function extractUnknownMembers(jsonText) {
    const all = scanTopLevelMembers(jsonText);
    if (all === null) { return null; }
    const unknown = all.filter(member => !KNOWN_NAMES.has(member.key));
    if (unknown.length === 0) { return null; }

    let blocked = unknown.length > UNKNOWN_MEMBER_LIMITS.members;
    let bytes = 0;
    const seen = new Set();
    for (const member of unknown) {
        bytes += encoder.encode(member.keyRaw).length + encoder.encode(member.raw).length + 2;
        if (member.depth > UNKNOWN_MEMBER_LIMITS.depth) { blocked = true; }
        if (seen.has(member.key)) { blocked = true; }
        seen.add(member.key);
        if (member.key === "minWriter") {
            const value = JSON.parse(member.raw);
            if (!Number.isInteger(value) || value > SUPPORTED_MIN_WRITER) { blocked = true; }
        }
    }
    if (bytes > UNKNOWN_MEMBER_LIMITS.bytes) { blocked = true; }

    const members = Object.freeze(unknown.map(member => Object.freeze({ key: member.key, keyRaw: member.keyRaw, raw: member.raw })));
    return Object.freeze({ members, blocked });
}

// Texto a acrescentar depois de `pad`: vazio, ou `,"k":valor,...` (começa por vírgula).
export function serializeUnknownMembers(unknown) {
    if (unknown === null || unknown === undefined) { return ""; }
    if (unknown.blocked) { throw new EntryNotPreservableError(); }
    return unknown.members.map(member => `,${member.keyRaw}:${member.raw}`).join("");
}
