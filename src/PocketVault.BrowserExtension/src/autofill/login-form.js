// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
function usable(field) {
    return field && field.disabled !== true && field.readOnly !== true;
}

function isPassword(field) {
    return usable(field) && String(field.type).toLowerCase() === "password";
}

function isUsername(field) {
    if (!usable(field)) return false;
    const type = String(field.type).toLowerCase();
    if (["email", "text", "tel"].includes(type)) return true;
    const hint = `${field.name ?? ""} ${field.autocomplete ?? ""}`.toLowerCase();
    return /user|email|login|identifier/.test(hint);
}

export function isSafeFillContext({ protocol, isTopFrame }) {
    return protocol === "https:" && isTopFrame === true;
}

export function findLoginFields(document) {
    for (const form of document?.forms ?? []) {
        const fields = [...form.querySelectorAll("input")];
        const password = fields.find(isPassword);
        const username = fields.find(isUsername);
        if (username && password) return { username, password };
    }
    return null;
}
