// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Indicador de força da password principal: orientação para quem a escolhe, nunca uma garantia criptográfica nem um requisito
// (o único requisito técnico é o comprimento mínimo do formulário). Só conta comprimento e variedade de caracteres.
export function passwordStrength(password) {
    const value = typeof password === "string" ? password : "";
    if (value.length === 0) return Object.freeze({ level: 0, label: "" });
    const classes = [/[a-z]/, /[A-Z]/, /[0-9]/, /[^A-Za-z0-9]/].filter(rule => rule.test(value)).length;
    const distinct = new Set(value).size;
    let level = 1;
    if (value.length >= 12 && distinct >= 6) level = 2;
    if (value.length >= 16 && classes >= 3 && distinct >= 9) level = 3;
    if (value.length >= 20 && classes >= 2 && distinct >= 12) level = 4;
    if (/^(.)\1+$/.test(value) || distinct < 4) level = 1;
    return Object.freeze({ level, label: ["", "Fraca", "Razoável", "Boa", "Forte"][level] });
}
