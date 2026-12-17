// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// R7-B3: o link de inscrição TOTP só aceita o esquema otpauth: (nunca javascript:, data:, http:…), mesmo que a resposta do
// servidor venha adulterada. Devolve a URI ou null.
export function otpauthHref(uri) {
    if (typeof uri !== "string" || uri.length > 2048) return null;
    try { return new URL(uri).protocol === "otpauth:" ? uri : null; } catch { return null; }
}
