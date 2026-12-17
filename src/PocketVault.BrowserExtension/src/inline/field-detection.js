// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Deteção dos campos que recebem o ícone do PocketVault (ADR-0107). Script clássico, carregado depois de
// save-prompt/form-detection.js no mundo isolado do content script e nos testes através de node:vm.
// Só olha para tipo, atributos e posição dos campos: NUNCA lê nem devolve valores digitados. Em caso de dúvida
// não devolve alvo (sem ícone). Pagamentos, OTP e pesquisa ficam de fora.
(() => {
    const base = globalThis.PocketVaultSavePromptDetection;
    const MAX_TARGETS = 4;
    const USERNAME_TYPES = new Set(["text", "email", "tel", ""]);
    const USERNAME_HINT = /user|e-?mail|login|identifier|account|nome[-_]?de[-_]?utilizador/i;
    const SEARCH_HINT = /search|pesquis|query|find/i;
    const NOT_LOGIN_HINT = /newsletter|subscri|coupon|cupao|promo|contact|message|mensagem|feedback|comment/i;

    function read(field, name) {
        try { const value = field[name]; return typeof value === "string" ? value : ""; } catch { return ""; }
    }
    function attribute(field, name) {
        try { const value = field.getAttribute?.(name); return typeof value === "string" ? value : ""; } catch { return ""; }
    }
    function tokens(field) {
        return `${read(field, "autocomplete")} ${attribute(field, "autocomplete")}`.trim().toLowerCase().split(/\s+/).filter(Boolean);
    }
    function typeOf(field) { return read(field, "type").toLowerCase(); }
    function hints(field) {
        return `${read(field, "name")} ${read(field, "id")} ${attribute(field, "aria-label")} ${attribute(field, "placeholder")}`.toLowerCase();
    }
    function usable(field, isVisible) {
        try {
            if (!field || typeof field !== "object" || field.disabled === true || field.readOnly === true) return false;
            return isVisible(field) === true;
        } catch { return false; }
    }
    // Grupo do campo: o <form>, ou o shadow root aberto que o contém, ou null (campos soltos do documento).
    function formOf(field) {
        try {
            if (field.form) return field.form;
            const root = field.getRootNode?.();
            return root && root.host ? root : null;
        } catch { return null; }
    }

    function pickUsername(candidates, firstPasswordIndex) {
        const before = candidates.filter(entry => entry.index < firstPasswordIndex && USERNAME_TYPES.has(typeOf(entry.field))
            && !base.isIgnoredField(entry.field) && !SEARCH_HINT.test(hints(entry.field)));
        const explicit = before.filter(entry => tokens(entry.field).some(token => token === "username" || token === "email"));
        if (explicit.length) return explicit[explicit.length - 1].field;
        const hinted = before.filter(entry => typeOf(entry.field) === "email" || USERNAME_HINT.test(hints(entry.field)));
        if (hinted.length) return hinted[hinted.length - 1].field;
        return before.length === 1 ? before[0].field : null;
    }

    // Primeira etapa de um login em duas etapas: só há campo de utilizador. Exige marcação explícita (autocomplete=username)
    // ou um único campo de texto, com pista de utilizador, num grupo sem mais campos (sinal de registo/contacto/newsletter).
    function pickLoneUsername(visible) {
        const texts = visible.filter(entry => USERNAME_TYPES.has(typeOf(entry.field)) && !base.isIgnoredField(entry.field));
        const usable = texts.filter(entry => !SEARCH_HINT.test(hints(entry.field)) && !NOT_LOGIN_HINT.test(hints(entry.field)));
        const explicit = usable.filter(entry => tokens(entry.field).includes("username"));
        if (explicit.length) return explicit.length === 1 ? { field: explicit[0].field, explicit: true } : null;
        if (texts.length !== 1 || usable.length !== 1) return null;
        const entry = usable[0];
        return typeOf(entry.field) === "email" || USERNAME_HINT.test(hints(entry.field)) ? { field: entry.field, explicit: false } : null;
    }

    // `fields` é a lista de <input> do documento por ordem de documento. Devolve [{ field, role, kind }]:
    // role = "username" | "password"; kind = "login" | "register" (register só tem alvos de password).
    function findTargets(fields, { isVisible } = {}) {
        try {
            if (!Array.isArray(fields) || typeof isVisible !== "function" || !base) return [];
            const groups = new Map();
            fields.forEach((field, index) => {
                const key = formOf(field);
                if (!groups.has(key)) groups.set(key, []);
                groups.get(key).push({ field, index });
            });
            const targets = [];
            const lone = [];
            for (const entries of groups.values()) {
                const visible = entries.filter(entry => usable(entry.field, isVisible));
                if (visible.some(entry => base.isPaymentField(entry.field))) continue;
                const passwords = visible.filter(entry => typeOf(entry.field) === "password" && !base.isIgnoredField(entry.field));
                if (!passwords.length) {
                    const candidate = pickLoneUsername(visible);
                    if (candidate) lone.push(candidate);
                    continue;
                }
                const marks = passwords.map(entry => tokens(entry.field));
                const hasCurrent = marks.some(list => list.includes("current-password"));
                const hasNew = marks.some(list => list.includes("new-password"));
                // Duas passwords sem marcação (criar + confirmar) ou qualquer new-password: criação de conta.
                // Três passwords sem marcação: provavelmente alteração de password (atual, nova, confirmar): sem ícone.
                if (passwords.length >= 3 && !hasNew) continue;
                const register = hasNew || (passwords.length >= 2 && !hasCurrent);
                if (register) {
                    const target = passwords.find(entry => tokens(entry.field).includes("new-password")) ?? passwords[0];
                    targets.push({ field: target.field, role: "password", kind: "register" });
                    continue;
                }
                // Alteração de password (atual + nova) ou três campos: sem ícone (não há credencial a preencher).
                if (passwords.length > 1) continue;
                const username = pickUsername(visible.filter(entry => typeOf(entry.field) !== "password"), passwords[0].index);
                if (username) targets.push({ field: username, role: "username", kind: "login" });
                targets.push({ field: passwords[0].field, role: "password", kind: "login" });
            }
            // Campos de utilizador sem password (1.ª etapa): os explícitos valem sempre; os só por pista exigem ser os únicos da página.
            const hinted = lone.filter(item => !item.explicit);
            for (const item of lone) if (item.explicit || hinted.length === 1) targets.push({ field: item.field, role: "username", kind: "login" });
            return targets.slice(0, MAX_TARGETS);
        } catch { return []; }
    }

    globalThis.PocketVaultInlineDetection = Object.freeze({ findTargets });
})();
