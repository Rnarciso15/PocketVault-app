// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { exactOriginPattern } from "../auth/server-origin.js";
import { INLINE_ICON_ORIGINS } from "../inline/origins.js";
import { INLINE_PASSWORD_MAX, INLINE_PASSWORD_MIN } from "../protocol/messages.js";

export { INLINE_ICON_ORIGINS };

export const INLINE_ICON_SCRIPT_ID = "pocketvault-inline-icon";
// form-detection.js só fornece o filtro de campos de pagamento/OTP (partilhado com o pedido «Guardar password?»).
const SCRIPT_FILES = Object.freeze(["save-prompt/form-detection.js", "inline/field-detection.js", "inline/content.js"]);

// Registo dinâmico do content script do ícone (ADR-0107). Só existe com a permissão de host concedida pelo
// utilizador, só no frame de topo e nunca nas páginas do próprio servidor PocketVault.
export function createInlineIconRegistration({ scripting, permissions, serverOrigin, origins = INLINE_ICON_ORIGINS }) {
    const ids = [INLINE_ICON_SCRIPT_ID];
    const available = Array.isArray(origins) && origins.length > 0;
    async function registered() {
        const scripts = await scripting.getRegisteredContentScripts({ ids });
        return Array.isArray(scripts) && scripts.some(script => script?.id === INLINE_ICON_SCRIPT_ID);
    }
    async function granted() {
        return available && (await permissions.contains({ origins: [...origins] })) === true;
    }
    async function disable() {
        if (await registered()) await scripting.unregisterContentScripts({ ids });
    }
    return Object.freeze({
        available,
        async isEnabled() {
            try { return available && await granted() && await registered(); } catch { return false; }
        },
        async enable() {
            if (!available) return "UNAVAILABLE";
            if (!(await granted())) return "PERMISSION_MISSING";
            if (!(await registered())) {
                await scripting.registerContentScripts([{
                    id: INLINE_ICON_SCRIPT_ID, js: [...SCRIPT_FILES], matches: [...origins],
                    excludeMatches: [exactOriginPattern(serverOrigin)], allFrames: false, runAt: "document_idle",
                    world: "ISOLATED", persistAcrossSessions: true
                }]);
            }
            return "ENABLED";
        },
        disable,
        // Permissão revogada (pelo browser ou pelo utilizador): remove o registo para o script deixar de correr.
        async reconcile() {
            try { if (!(await granted())) await disable(); } catch { /* Sem API não há registo a manter. */ }
        }
    });
}

function isPageUrl(value) {
    try {
        const url = new URL(value);
        if (url.username || url.password || !url.hostname) return false;
        return url.protocol === "https:" || (url.protocol === "http:" && ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname));
    } catch { return false; }
}

// Entrega ao separador do menu a password gerada localmente, para o content script a escrever nos campos de criação de conta.
// Passa só pelo canal runtime/tabs da extensão (a página não o observa); nada é guardado nem registado.
export function createInlinePasswordDelivery({ tabs }) {
    return async function deliver({ tabId, password, documentId }) {
        let delivered = password;
        try {
            if (!Number.isSafeInteger(tabId) || typeof delivered !== "string" || delivered.length < INLINE_PASSWORD_MIN || delivered.length > INLINE_PASSWORD_MAX) return { state: "STALE" };
            const [active] = await tabs.query({ active: true, lastFocusedWindow: true });
            if (active?.id !== tabId || !isPageUrl(active.url)) return { state: "UNSUPPORTED_PAGE" };
            const response = await tabs.sendMessage(tabId, { type: "INLINE_APPLY_PASSWORD", password: delivered }, { frameId: 0, ...(typeof documentId === "string" ? { documentId } : {}) });
            return { state: response?.ok === true ? "FILLED" : "NO_FORM" };
        } catch { return { state: "STALE" }; }
        finally { delivered = ""; }
    };
}
