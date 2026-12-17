// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Heurística de deteção do pedido «Guardar password?». Script clássico: é carregado antes de
// content.js no mundo isolado do content script e nos testes através de node:vm. Em caso de dúvida
// devolve null (não pedir). Nunca devolve a password atual de um formulário de alteração.
(() => {
    const MAX_PASSWORD = 4096;
    const MAX_USERNAME = 2048;
    const IGNORED_TYPES = new Set(["hidden", "checkbox", "radio", "submit", "button", "reset", "image", "file", "search", "range", "color", "date", "datetime-local", "month", "week", "time", "number"]);
    const USERNAME_TYPES = new Set(["text", "email", "tel", ""]);
    const PAYMENT_HINT = /(^|[^a-z])(cc|cvv|cvc|csc|cvn|card|cardnumber|ccnum|iban|bic|swift|expiry|expiration)([^a-z]|$)|card[-_]?(number|num|cvc|cvv)|security[-_]?code/i;
    const OTP_HINT = /(^|[^a-z])(otp|totp|hotp|2fa|mfa|pin|one[-_]?time|verification[-_]?code|auth[-_]?code|sms[-_]?code|captcha|token)([^a-z]|$)/i;
    const USERNAME_HINT = /user|e-?mail|login|identifier|account|nome[-_]?de[-_]?utilizador/i;

    function read(field, name) {
        try { const value = field[name]; return typeof value === "string" ? value : ""; } catch { return ""; }
    }
    function attribute(field, name) {
        try { const value = field.getAttribute?.(name); return typeof value === "string" ? value : ""; } catch { return ""; }
    }
    function tokens(field) {
        return `${read(field, "autocomplete")} ${attribute(field, "autocomplete")}`.trim().toLowerCase().split(/\s+/).filter(Boolean);
    }
    function hints(field) {
        return `${read(field, "name")} ${read(field, "id")} ${attribute(field, "aria-label")} ${attribute(field, "placeholder")}`.toLowerCase();
    }
    function typeOf(field) { return read(field, "type").toLowerCase(); }
    function usable(field, isVisible) {
        try {
            if (!field || typeof field !== "object" || field.disabled === true || field.readOnly === true) return false;
            return isVisible(field) === true;
        } catch { return false; }
    }
    function isPaymentField(field) {
        const autocomplete = tokens(field);
        return autocomplete.some(token => token.startsWith("cc-") || token === "transaction-amount" || token === "transaction-currency")
            || PAYMENT_HINT.test(`${read(field, "name")} ${read(field, "id")}`);
    }
    function isIgnoredField(field) {
        const autocomplete = tokens(field);
        return IGNORED_TYPES.has(typeOf(field)) || attribute(field, "role").toLowerCase() === "searchbox"
            || autocomplete.includes("one-time-code") || OTP_HINT.test(hints(field));
    }

    function pickUsername(fields) {
        const candidates = fields.filter(field => USERNAME_TYPES.has(typeOf(field)) && !isIgnoredField(field) && read(field, "value").trim());
        const explicit = candidates.filter(field => tokens(field).some(token => token === "username" || token === "email"));
        if (explicit.length === 1) return explicit[0];
        if (explicit.length > 1) return undefined;
        const hinted = candidates.filter(field => USERNAME_HINT.test(hints(field)) || typeOf(field) === "email");
        if (hinted.length > 1) return undefined;
        return hinted[0] ?? null;
    }

    function classifyPasswords(passwords) {
        const values = passwords.map(field => read(field, "value"));
        const isCurrent = passwords.map(field => tokens(field).includes("current-password"));
        const isNew = passwords.map(field => tokens(field).includes("new-password"));
        if (passwords.length === 1) return { kind: isNew[0] ? "register" : "login", index: 0 };
        if (passwords.length === 2) {
            if (values[0] === values[1]) return isCurrent.some(Boolean) ? null : { kind: "register", index: 0 };
            const current = isCurrent.indexOf(true);
            const next = isNew.indexOf(true);
            if (current !== -1 && next !== -1 && current !== next) return { kind: "change", index: next };
            return null;
        }
        if (passwords.length === 3) {
            const currentByMark = isCurrent.filter(Boolean).length === 1 ? isCurrent.indexOf(true) : -1;
            // Sem marcação: a atual é o único valor diferente dos outros dois (que têm de ser iguais).
            const odd = [0, 1, 2].findIndex(index => {
                const [a, b] = [0, 1, 2].filter(other => other !== index).map(other => values[other]);
                return a === b && a !== values[index];
            });
            const current = currentByMark !== -1 ? currentByMark : odd;
            if (current === -1) return null;
            const rest = [0, 1, 2].filter(index => index !== current);
            if (values[rest[0]] !== values[rest[1]] || values[rest[0]] === values[current]) return null;
            return { kind: "change", index: rest[0] };
        }
        return null;
    }

    function classifyFields(rawFields, { isVisible } = {}) {
        try {
            if (!Array.isArray(rawFields) || typeof isVisible !== "function") return null;
            const fields = rawFields.filter(field => usable(field, isVisible));
            if (fields.some(isPaymentField)) return null;
            const passwords = fields.filter(field => typeOf(field) === "password" && !isIgnoredField(field) && read(field, "value").length > 0);
            if (passwords.length < 1 || passwords.some(field => read(field, "value").length > MAX_PASSWORD)) return null;
            const classification = classifyPasswords(passwords);
            if (!classification) return null;
            const usernameField = pickUsername(fields.filter(field => typeOf(field) !== "password"));
            if (usernameField === undefined) return null;
            const username = usernameField ? read(usernameField, "value").trim() : "";
            if (username.length > MAX_USERNAME) return null;
            const passwordField = passwords[classification.index];
            return { kind: classification.kind, username, password: read(passwordField, "value"), usernameField, passwordField };
        } catch { return null; }
    }

    globalThis.PocketVaultSavePromptDetection = Object.freeze({ classifyFields, isPaymentField, isIgnoredField });
})();
