// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { exactOriginPattern } from "../auth/server-origin.js";
import { SAVE_PROMPT_ORIGINS } from "../save-prompt/origins.js";

export { SAVE_PROMPT_ORIGINS };

export const SAVE_PROMPT_SCRIPT_ID = "pocketvault-save-prompt";
const SCRIPT_FILES = Object.freeze(["save-prompt/form-detection.js", "save-prompt/content.js"]);

// Registo dinâmico do content script. Só existe com a permissão de host concedida pelo utilizador e
// enquanto houver caminho de escrita no cofre; nunca corre nas páginas do próprio servidor PocketVault.
export function createSavePromptRegistration({ scripting, permissions, serverOrigin, isWriteAvailable, onBeforeDisable = () => {} }) {
    const ids = [SAVE_PROMPT_SCRIPT_ID];
    async function registered() {
        const scripts = await scripting.getRegisteredContentScripts({ ids });
        return Array.isArray(scripts) && scripts.some(script => script?.id === SAVE_PROMPT_SCRIPT_ID);
    }
    async function granted() {
        return (await permissions.contains({ origins: [...SAVE_PROMPT_ORIGINS] })) === true;
    }
    async function disable() {
        let hasRegistration;
        try { hasRegistration = await registered(); }
        finally { onBeforeDisable(); }
        if (hasRegistration) await scripting.unregisterContentScripts({ ids });
    }
    return Object.freeze({
        async isEnabled() {
            try { return isWriteAvailable() === true && await granted() && await registered(); } catch { return false; }
        },
        async enable() {
            if (isWriteAvailable() !== true) return "WRITE_UNAVAILABLE";
            if (!(await granted())) return "PERMISSION_MISSING";
            if (!(await registered())) {
                await scripting.registerContentScripts([{
                    id: SAVE_PROMPT_SCRIPT_ID, js: [...SCRIPT_FILES], matches: [...SAVE_PROMPT_ORIGINS],
                    excludeMatches: [exactOriginPattern(serverOrigin)], allFrames: false, runAt: "document_idle",
                    world: "ISOLATED", persistAcrossSessions: true
                }]);
            }
            return "ENABLED";
        },
        disable,
        async reconcile() {
            try { if (isWriteAvailable() !== true || !(await granted())) await disable(); } catch { /* Sem API não há registo a manter. */ }
        }
    });
}

// Procura entradas do mesmo host. A password candidata só segue para o offscreen quando a entrada
// já é desse host (FIND_MATCHING_ENTRIES não a leva); qualquer falha ou limite rejeita (falha fechada).
export function createCandidateLookup({ listVaultEntryPage, sendOffscreen, maxPages = 250 }) {
    return async function findExisting({ vaultId, pageUrl, username, password }) {
        const matches = [];
        const seen = new Set();
        let cursor = null;
        for (let pages = 0; ; pages++) {
            if (pages >= maxPages) throw new Error("LOOKUP_LIMIT");
            const page = await listVaultEntryPage(vaultId, cursor);
            if (!page || !Array.isArray(page.entries) || page.entries.length > 1) throw new Error("INVALID_SERVER_RESPONSE");
            for (const record of page.entries) {
                const entries = [{ entryId: record.entryId, envelope: record.envelope }];
                const host = await sendOffscreen("FIND_MATCHING_ENTRIES", { vaultId, pageUrl, entries, allowSubdomains: false });
                if (host?.type !== "MATCHING_ENTRIES" || !Array.isArray(host.entries)) throw new Error("LOOKUP_FAILED");
                if (host.entries.length === 0) continue;
                const compared = await sendOffscreen("COMPARE_SAVE_CANDIDATE", { vaultId, pageUrl, entries, username, password });
                if (compared?.type !== "SAVE_CANDIDATE_COMPARISON" || !Array.isArray(compared.matches)) throw new Error("LOOKUP_FAILED");
                for (const match of compared.matches) {
                    if (match?.entryId !== record.entryId) throw new Error("LOOKUP_FAILED");
                    matches.push({ entryId: match.entryId, name: match.name, sameUsername: match.sameUsername === true, samePassword: match.samePassword === true, envelope: record.envelope, ...(record.revision ? { revision: record.revision } : {}) });
                }
            }
            cursor = page.nextAfter ?? null;
            if (cursor === null) return { matches };
            if (seen.has(cursor)) throw new Error("INVALID_SERVER_RESPONSE");
            seen.add(cursor);
        }
    };
}

// Escrita = cifrar no offscreen + enviar o envelope. `upload` é a porta de envio para o servidor;
// enquanto a extensão só tiver `vault.read` não existe, e sem ela não há writer (nada é capturado).
export function createCredentialWriter({ sendOffscreen, upload = null }) {
    if (typeof upload !== "function") return null;
    return Object.freeze({
        async save({ vaultId, entryId, existingEnvelope, expectedRevision = null, url, name, username, password, category }) {
            const update = typeof entryId === "string";
            const fields = { vaultId, url, name, username, password, category };
            if (update) Object.assign(fields, { entryId, existingEnvelope });
            try {
                const sealed = await sendOffscreen("ENCRYPT_SAVE_CANDIDATE", fields);
                fields.password = "";
                if (sealed?.type !== "SAVE_CANDIDATE_ENCRYPTED" || typeof sealed.entryId !== "string" || typeof sealed.envelope !== "string") return { ok: false };
                if (update && sealed.entryId.toLowerCase() !== entryId.toLowerCase()) return { ok: false };
                const result = await upload({ vaultId, entryId: sealed.entryId, envelope: sealed.envelope, update,
                    ...(update ? { expectedRevision } : {}) });
                return { ok: result?.ok === true };
            } catch { return { ok: false }; }
            finally { fields.password = ""; }
        }
    });
}
