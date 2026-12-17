// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Desfazer/refazer próprios do editor de notas ao vivo.
//
// O undo nativo do contenteditable parte-se quando o DOM é reescrito, por isso o editor guarda o seu: cada passo é a
// diferença mínima entre dois textos (prefixo e sufixo comuns) e as seleções de antes e de depois. Escrever ou apagar
// em sequência junta-se num só passo até haver uma pausa. Sem DOM: o relógio é injetado.

const DEFAULT_LIMIT = 300;
const DEFAULT_MAX_BYTES = 4 * 1024 * 1024;
const DEFAULT_GROUP_MS = 1000;

function difference(before, after) {
    const limit = Math.min(before.length, after.length);
    let prefix = 0;
    while (prefix < limit && before.charCodeAt(prefix) === after.charCodeAt(prefix)) prefix++;
    let suffix = 0;
    while (suffix < limit - prefix && before.charCodeAt(before.length - 1 - suffix) === after.charCodeAt(after.length - 1 - suffix)) suffix++;
    return { at: prefix, removed: before.slice(prefix, before.length - suffix), inserted: after.slice(prefix, after.length - suffix) };
}

const sizeOf = entry => entry.removed.length + entry.inserted.length + 64;

export function createHistory({ now = Date.now, limit = DEFAULT_LIMIT, maxBytes = DEFAULT_MAX_BYTES, groupMs = DEFAULT_GROUP_MS } = {}) {
    let past = [];
    let future = [];
    let bytes = 0;

    const trim = () => {
        while (past.length > limit || (bytes > maxBytes && past.length > 1)) bytes -= sizeOf(past.shift());
    };

    const merges = (last, entry, kind, time) => {
        if (!last || last.kind !== kind || (kind !== "typing" && kind !== "delete") || time - last.time > groupMs) return false;
        if (kind === "typing") return last.removed === "" && entry.removed === "" && entry.at === last.at + last.inserted.length;
        return last.inserted === "" && entry.inserted === "" && (entry.at + entry.removed.length === last.at || entry.at === last.at);
    };

    const apply = (value, entry, forward) => {
        const from = forward ? entry.removed : entry.inserted;
        const to = forward ? entry.inserted : entry.removed;
        if (value.slice(entry.at, entry.at + from.length) !== from) return null;
        const selection = forward ? entry.after : entry.before;
        return { value: value.slice(0, entry.at) + to + value.slice(entry.at + from.length), selectionStart: selection.start, selectionEnd: selection.end };
    };

    return {
        /// Regista a passagem de `before` a `after` ({ value, selectionStart, selectionEnd }). `kind`: "typing", "delete" ou qualquer outro (nunca agrupa).
        record(before, after, kind = "other") {
            if (before.value === after.value) return;
            const time = now();
            const entry = {
                ...difference(before.value, after.value), kind, time,
                before: { start: before.selectionStart, end: before.selectionEnd },
                after: { start: after.selectionStart, end: after.selectionEnd }
            };
            future = [];
            const last = past[past.length - 1];
            if (merges(last, entry, kind, time)) {
                bytes -= sizeOf(last);
                if (kind === "typing") last.inserted += entry.inserted;
                else if (entry.at === last.at) last.removed += entry.removed;
                else { last.at = entry.at; last.removed = entry.removed + last.removed; }
                last.after = entry.after;
                last.time = time;
                bytes += sizeOf(last);
                return;
            }
            past.push(entry);
            bytes += sizeOf(entry);
            trim();
        },
        canUndo: () => past.length > 0,
        canRedo: () => future.length > 0,
        /// Desfaz o último passo sobre o texto atual; devolve o estado a mostrar ou null.
        undo(value) {
            const entry = past.pop();
            if (!entry) return null;
            bytes -= sizeOf(entry);
            const result = apply(value, entry, false);
            if (!result) { this.clear(); return null; }
            future.push(entry);
            return result;
        },
        redo(value) {
            const entry = future.pop();
            if (!entry) return null;
            const result = apply(value, entry, true);
            if (!result) { this.clear(); return null; }
            past.push(entry);
            bytes += sizeOf(entry);
            return result;
        },
        clear() { past = []; future = []; bytes = 0; }
    };
}
