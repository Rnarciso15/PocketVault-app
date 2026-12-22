// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Importação de passwords de um CSV, lida no browser: o ficheiro nunca vai à rede. Só lê e planeia; quem grava é a
// página do cofre, entrada a entrada e já cifrada. Formatos e regra de duplicados (site + utilizador) como no Desktop.

export const MAX_IMPORT_BYTES = 5 * 1024 * 1024;
export const MAX_IMPORT_ROWS = 5000;

export class VaultImportError extends Error {
    constructor(reason) { super(reason); this.name = "VaultImportError"; this.reason = reason; }
}

/// RFC 4180: aspas, aspas duplicadas, vírgulas e quebras de linha dentro de aspas. As linhas vazias ignoram-se.
export function parseCsv(text) {
    const rows = [];
    let row = [], field = "", quoted = false;
    const endRow = () => {
        row.push(field);
        field = "";
        if (row.some(value => value !== "")) rows.push(row);
        row = [];
        if (rows.length > MAX_IMPORT_ROWS + 1) throw new VaultImportError("too-many");
    };
    const source = text.charCodeAt(0) === 0xFEFF ? text.slice(1) : text;
    for (let i = 0; i < source.length; i++) {
        const c = source[i];
        if (quoted) {
            if (c !== "\"") field += c;
            else if (source[i + 1] === "\"") { field += "\""; i++; }
            else quoted = false;
        } else if (c === "\"" && field === "") quoted = true;
        else if (c === ",") { row.push(field); field = ""; }
        else if (c === "\n") endRow();
        else if (c !== "\r") field += c;
    }
    if (quoted) throw new VaultImportError("format");
    if (field !== "" || row.length > 0) endRow();
    return rows;
}

const COLUMNS = Object.freeze({
    name: ["name", "title"],
    url: ["url", "login_uri", "website"],
    username: ["username", "login_username"],
    password: ["password", "login_password"],
    notes: ["note", "notes"],
    category: ["folder", "group"],
    favorite: ["favorite"]
});

function hostOf(url) {
    const value = String(url ?? "").trim();
    if (!value) return "";
    try { return new URL(/^[a-z][a-z0-9+.-]*:/i.test(value) ? value : `https://${value}`).hostname.replace(/^www\./, "").toLowerCase(); } catch { return ""; }
}

const keyOf = entry => {
    const host = hostOf(entry.url);
    return host ? `${host}\n${String(entry.username ?? "").trim().toLowerCase()}` : null;
};

/// Devolve { rows: [{ status: "new" | "duplicate" | "invalid", entry }], counts }. Nada é gravado.
export function planImport(text, existing = []) {
    const [header, ...records] = parseCsv(text);
    const names = (header ?? []).map(value => value.trim().toLowerCase());
    const at = Object.fromEntries(Object.entries(COLUMNS).map(([field, aliases]) => [field, names.findIndex(name => aliases.includes(name))]));
    if (at.password < 0 || at.username < 0 || (at.name < 0 && at.url < 0)) throw new VaultImportError("format");

    const seen = new Set(existing.map(keyOf).filter(Boolean));
    const counts = { new: 0, duplicate: 0, invalid: 0 };
    const rows = records.map(record => {
        const read = field => at[field] < 0 ? "" : record[at[field]] ?? "";
        const url = read("url").trim();
        const entry = {
            name: read("name").trim() || hostOf(url),
            username: read("username"),
            password: read("password"),
            url,
            notes: read("notes"),
            category: read("category").trim() || null,
            isFavorite: read("favorite").trim() === "1"
        };
        let status = "new";
        if (!entry.name || !entry.password) status = "invalid";
        else {
            const key = keyOf(entry);
            if (key !== null && seen.has(key)) status = "duplicate";
            else if (key !== null) seen.add(key);
        }
        counts[status] += 1;
        return Object.freeze({ status, entry: Object.freeze(entry) });
    });
    return { rows, counts };
}
