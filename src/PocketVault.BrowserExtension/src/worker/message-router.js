// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { PREPARED_UNLOCK_TTL_MS } from "../protocol/messages.js";
import { validateInlineMenuMessage, validatePopupMessage } from "../protocol/validate-message.js";

const FAILURE = "INVALID_MESSAGE";

function createOperationId(randomBytes) {
    const bytes = randomBytes(16);
    if (!(bytes instanceof Uint8Array) || bytes.length !== 16) throw new Error("CSPRNG_UNAVAILABLE");
    let binary = "";
    for (const byte of bytes) binary += String.fromCharCode(byte);
    return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");
}

export function createWorkerMessageRouter({ runtime, handlers, getGeneration = () => 0, isInlineMenuEnabled = async () => false, getMenuBinding = () => null, invalidateGeneration = () => {}, now = () => Date.now(), randomBytes = (length) => crypto.getRandomValues(new Uint8Array(length)) }) {
    const seen = new Set();
    let prepared = null;
    return async (rawMessage, sender) => {
        // O menu do ícone nos campos (iframe com sender.tab) só é aceite com a funcionalidade ligada e nunca para
        // desbloquear, copiar ou escrever: o conjunto de tipos é fechado em validateInlineMenuMessage.
        const popupMessage = validatePopupMessage(rawMessage, sender, runtime);
        const menuMessage = popupMessage ? null : validateInlineMenuMessage(rawMessage, sender, runtime);
        const message = popupMessage ?? menuMessage;
        const source = menuMessage ? Object.freeze({ via: "inline-menu", tabId: sender.tab.id, frameId: sender.frameId, documentId: typeof sender.documentId === "string" ? sender.documentId : null }) : Object.freeze({ via: "popup" });
        if (menuMessage && !(await isInlineMenuEnabled().catch(() => false))) return { ok: false, requestId: typeof rawMessage?.requestId === "string" ? rawMessage.requestId.slice(0, 64) : "", error: FAILURE };
        // O menu só é servido se o worker o associou ao menu aberto pelo content script (nonce); um iframe embutido
        // pela própria página nunca é associado. Menu de registo só pede a password; o de login só as credenciais.
        if (menuMessage) {
            const binding = getMenuBinding(source);
            if (binding?.kind !== (message.type === "INLINE_FILL_PASSWORD" ? "register" : "login")) return { ok: false, requestId: message.requestId, error: FAILURE };
        }
        if (!message || seen.has(message.requestId) || (message.generation !== undefined && message.generation !== getGeneration())) {
            return { ok: false, requestId: typeof rawMessage?.requestId === "string" ? rawMessage.requestId.slice(0, 64) : "", error: FAILURE };
        }
        seen.add(message.requestId);
        if (message.type === "LOCK" || message.type === "AUTH_LOGOUT") {
            const previousGeneration = getGeneration();
            prepared = null;
            invalidateGeneration();
            if (getGeneration() <= previousGeneration) return { ok: false, requestId: message.requestId, error: FAILURE };
        }
        const handler = handlers?.[message.type];
        if (typeof handler !== "function") return { ok: false, requestId: message.requestId, error: FAILURE };
        const generation = getGeneration();

        if (message.type === "PREPARE_VAULT_UNLOCK") {
            let operationId;
            try { operationId = createOperationId(randomBytes); } catch { return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" }; }
            const expiresAt = now() + PREPARED_UNLOCK_TTL_MS;
            const record = { operationId, generation, expiresAt, vaultId: message.vaultId, state: "PREPARING" };
            prepared = record;
            try {
                const ack = await handler({ ...message, operationId, generation, expiresAt }, {
                    isCurrent: () => prepared === record && getGeneration() === generation && now() < expiresAt
                });
                if (prepared !== record || getGeneration() !== generation || now() >= expiresAt || ack?.type !== "VAULT_PREPARED" || ack.operationId !== operationId || ack.generation !== generation || ack.expiresAt !== expiresAt) {
                    if (prepared === record) prepared = null;
                    return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                }
                record.state = "PREPARED";
                return { ok: true, requestId: message.requestId, type: "VAULT_PREPARED", operationId, generation, expiresAt };
            } catch { if (prepared === record) prepared = null; return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" }; }
        }

        if (message.type === "CANCEL_PREPARED_UNLOCK") {
            if (!prepared || prepared.operationId !== message.operationId || prepared.generation !== message.generation) return { ok: false, requestId: message.requestId, error: FAILURE };
            prepared = null;
            const previousGeneration = getGeneration();
            invalidateGeneration();
            if (getGeneration() <= previousGeneration) return { ok: false, requestId: message.requestId, error: FAILURE };
            const cancelGeneration = getGeneration();
            try {
                const result = await handler({ ...message, generation: cancelGeneration });
                if (getGeneration() !== cancelGeneration || !(result?.type === "VAULT_LOCKED" || (result?.ok === true && result?.state === "LOCKED"))) return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                return { ok: true, requestId: message.requestId, type: "VAULT_LOCKED", generation: cancelGeneration };
            }
            catch { return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" }; }
        }

        if (message.type === "VAULT_UNLOCK") {
            const record = prepared;
            if (!record || record.state !== "PREPARED" || record.operationId !== message.operationId || record.generation !== message.generation || generation !== record.generation || now() >= record.expiresAt) {
                if (record && now() >= record.expiresAt) prepared = null;
                return { ok: false, requestId: message.requestId, error: FAILURE };
            }
            record.state = "UNLOCKING";
            try {
                const forwarded = { ...message };
                let result;
                try { result = await handler(forwarded); }
                finally { forwarded.password = ""; message.password = ""; }
                if (prepared !== record || getGeneration() !== generation || result?.ok !== true || result?.state !== "UNLOCKED") {
                    if (prepared === record) prepared = null;
                    return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                }
                prepared = null;
                return { ok: true, requestId: message.requestId, type: "VAULT_UNLOCKED", generation };
            } catch { if (prepared === record) prepared = null; return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" }; }
        }

        const operationGeneration = getGeneration();
        try {
            const result = await handler(message, source);
            if (getGeneration() !== operationGeneration && message.type !== "LOCK" && message.type !== "AUTH_LOGOUT" && message.type !== "GET_VAULT_STATUS") return { ok: false, requestId: message.requestId, error: FAILURE };
            if (["GET_VAULT_MODE", "SELECT_VAULT_MODE"].includes(message.type)) return {
                ok: true, requestId: message.requestId,
                mode: result?.mode === "DESKTOP" ? "DESKTOP" : "WEB",
                available: { web: result?.available?.web === true, desktop: result?.available?.desktop === true }
            };
            if (message.type === "GET_STATUS" && result && typeof result.status === "string") {
                const status = result?.status === "AUTHENTICATED" ? "AUTHENTICATED" : "SIGNED_OUT";
                return { ok: true, requestId: message.requestId, accountStatus: status, generation: getGeneration() };
            }
            if (message.type === "GET_VAULT_STATUS") {
                const unlocked = result?.state === "UNLOCKED";
                const vaultId = unlocked && typeof result?.vaultId === "string" && /^[A-Za-z0-9_-]{1,128}$/.test(result.vaultId) ? result.vaultId : undefined;
                return { ok: true, requestId: message.requestId, vaultStatus: unlocked ? "UNLOCKED" : "LOCKED", generation: Number.isSafeInteger(result?.generation) ? result.generation : getGeneration(), ...(vaultId ? { vaultId } : {}) };
            }
            if (message.type === "AUTH_START") {
                return typeof result?.operationId === "string" && typeof result.authorizationUrl === "string" && Number.isSafeInteger(result.expiresAt)
                    ? { ok: true, requestId: message.requestId, operationId: result.operationId, authorizationUrl: result.authorizationUrl, expiresAt: result.expiresAt }
                    : { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
            }
            if (message.type === "AUTH_COMPLETE") {
                return result?.status === "AUTHENTICATED"
                    ? { ok: true, requestId: message.requestId, accountStatus: "AUTHENTICATED" }
                    : { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
            }
            if (message.type === "AUTH_CANCEL") {
                return { ok: true, requestId: message.requestId };
            }
            if (message.type === "LIST_VAULTS") {
                const vaultIds = Array.isArray(result) ? result.map((vault) => vault?.vaultId).filter((id) => typeof id === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(id)) : [];
                return { ok: true, requestId: message.requestId, vaults: vaultIds.map((vaultId) => ({ vaultId })) };
            }
            if (message.type === "INLINE_ICON_SETTINGS") return { ok: true, requestId: message.requestId, enabled: result?.enabled === true, available: result?.available === true };
            if (message.type === "INLINE_ICON_SET_ENABLED") {
                const states = ["ENABLED", "DISABLED", "PERMISSION_MISSING", "UNAVAILABLE"];
                return states.includes(result?.state) ? { ok: true, requestId: message.requestId, state: result.state } : { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
            }
            if (message.type === "INLINE_FILL_PASSWORD") {
                const states = ["FILLED", "STALE", "UNSUPPORTED_PAGE", "NO_FORM"];
                return { ok: true, requestId: message.requestId, state: states.includes(result?.state) ? result.state : "STALE" };
            }
            if (message.type === "SAVE_PROMPT_SET_ENABLED") {
                const states = ["ENABLED", "DISABLED", "PERMISSION_MISSING", "WRITE_UNAVAILABLE"];
                return states.includes(result?.state) ? { ok: true, requestId: message.requestId, state: result.state } : { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
            }
            if (["SAVE_PROMPT_SETTINGS", "SAVE_PROMPT_NEVER_REMOVE"].includes(message.type)) {
                const neverSites = Array.isArray(result?.neverSites) ? result.neverSites.filter(host => typeof host === "string" && host.length >= 1 && host.length <= 253).slice(0, 500) : [];
                return message.type === "SAVE_PROMPT_NEVER_REMOVE" ? { ok: true, requestId: message.requestId, neverSites }
                    : { ok: true, requestId: message.requestId, enabled: result?.enabled === true, available: result?.available === true, neverSites };
            }
            if (message.type === "LIST_MATCHING_CREDENTIALS") {
                const allowedStates = ["READY", "LOCKED", "UNSUPPORTED_PAGE", "STALE", "ERROR"];
                const entries = Array.isArray(result?.entries) ? result.entries.slice(0, 100).filter(entry => entry
                    && typeof entry.entryId === "string" && typeof entry.name === "string" && typeof entry.username === "string"
                    && typeof entry.credentialHost === "string" && typeof entry.requiresSubdomainConsent === "boolean")
                    .map(entry => ({ entryId: entry.entryId, name: entry.name.slice(0, 512), username: entry.username.slice(0, 2048),
                        credentialHost: entry.credentialHost.slice(0, 253), requiresSubdomainConsent: entry.requiresSubdomainConsent })) : [];
                const pageHost = typeof result?.pageHost === "string" ? result.pageHost.slice(0, 253) : "";
                return { ok: true, requestId: message.requestId, state: allowedStates.includes(result?.state) ? result.state : "ERROR", entries, pageHost };
            }
            if (message.type === "SEARCH_CREDENTIALS") {
                const allowedStates = ["READY", "LOCKED", "STALE", "ERROR"];
                const entries = Array.isArray(result?.entries) ? result.entries.slice(0, 30).filter(entry => entry
                    && typeof entry.entryId === "string" && typeof entry.name === "string" && typeof entry.username === "string" && typeof entry.credentialHost === "string")
                    .map(entry => ({ entryId: entry.entryId, name: entry.name.slice(0, 512), username: entry.username.slice(0, 2048), credentialHost: entry.credentialHost.slice(0, 253) })) : [];
                return { ok: true, requestId: message.requestId, state: allowedStates.includes(result?.state) ? result.state : "ERROR", entries, truncated: result?.truncated === true };
            }
            if (message.type === "FILL_CREDENTIAL") {
                const allowedStates = ["FILLED", "LOCKED", "UNSUPPORTED_PAGE", "NO_LOGIN_FORM", "STALE"];
                const state = allowedStates.includes(result?.state) ? result.state : "STALE";
                const step = state === "FILLED" && ["FULL", "USERNAME", "PASSWORD"].includes(result?.step) ? result.step : undefined;
                return { ok: true, requestId: message.requestId, state, ...(step ? { step } : {}) };
            }
            if (message.type === "COPY_CREDENTIAL_PASSWORD" || message.type === "COPY_SEARCH_PASSWORD") {
                const allowedStates = ["COPIED", "LOCKED", "UNSUPPORTED_PAGE", "NOT_FOUND", "STALE", "ERROR"];
                return { ok: true, requestId: message.requestId, state: allowedStates.includes(result?.state) ? result.state : "ERROR" };
            }
            return { ok: true, requestId: message.requestId };
        } catch { return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" }; }
    };
}
