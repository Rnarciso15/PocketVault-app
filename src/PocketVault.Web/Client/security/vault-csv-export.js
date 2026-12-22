// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Exportação das passwords para CSV, gerada no browser a partir das entradas já desencriptadas: nada vai à rede.
// Os três formatos são os do Desktop (PasswordExportService) e têm importador no PocketVault, para ida e volta.
//
// O ficheiro NÃO é cifrado. Não se protege contra «injeção de fórmulas» (prefixar «=», «+», «-», «@»): isso alteraria
// passwords legítimas e a importação noutro gestor ficaria com uma password errada; o aviso do diálogo diz para não o
// abrir numa folha de cálculo.
import { t, tf } from "../i18n/i18n.js";

export const EXPORT_FORMATS = Object.freeze(["google", "bitwarden", "keepass"]);

const HEADERS = Object.freeze({
    google: "name,url,username,password,note",
    bitwarden: "folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp",
    keepass: "Group,Title,Username,Password,URL,Notes,TOTP"
});

/// RFC 4180: aspas quando há vírgula, aspas, quebra de linha ou espaços nas pontas; as aspas duplicam-se.
export function quoteCsv(value) {
    const text = value === null || value === undefined ? "" : String(value);
    const needs = text.length > 0 && (/[",\r\n]/.test(text) || /^\s|\s$/.test(text));
    return needs ? `"${text.replace(/"/g, '""')}"` : text;
}

function row(entry, format) {
    const q = quoteCsv;
    if (format === "bitwarden")
        return [q(entry.category), entry.isFavorite ? "1" : "0", "login", q(entry.name), q(entry.notes), "", "0", q(entry.url), q(entry.username), q(entry.password), ""].join(",");
    if (format === "keepass")
        return [q(entry.category), q(entry.name), q(entry.username), q(entry.password), q(entry.url), q(entry.notes), ""].join(",");
    return [q(entry.name), q(entry.url), q(entry.username), q(entry.password), q(entry.notes)].join(",");
}

/// Devolve o texto CSV (linhas com CRLF, ordenadas por nome) para as entradas dadas.
export function buildVaultCsv(entries, format = "google") {
    if (!EXPORT_FORMATS.includes(format)) throw new RangeError(t("Formato de exportação desconhecido."));
    const ordered = [...entries].sort((a, b) => String(a.name ?? "").localeCompare(String(b.name ?? ""), undefined, { sensitivity: "base" }));
    return [HEADERS[format], ...ordered.map(entry => row(entry, format))].join("\r\n") + "\r\n";
}

export function exportCsvFileName(format = "google") {
    return `pocketvault-passwords-${EXPORT_FORMATS.includes(format) ? format : "google"}.csv`;
}
