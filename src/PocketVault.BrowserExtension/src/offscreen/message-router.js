// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { isWorkerSender, validateWorkerMessage } from "../protocol/validate-message.js";
import { PREPARED_UNLOCK_TTL_MS } from "../protocol/messages.js";

export function createOffscreenMessageRouter({ runtime, handlers, getGeneration = () => 0, invalidateGeneration = () => {}, now = () => Date.now(), pendingCopyTtlMs = 5_000 }) {
    const seen = new Set();
    const preparedCopies = new Map();
    let prepared = null;
    return async (rawMessage, sender) => {
        const message = validateWorkerMessage(rawMessage, sender, runtime);
        const currentGeneration = getGeneration();
        const isLock = message?.type === "LOCK_VAULT";
        const isBootstrap = message?.type === "SYNC_LOCKED_GENERATION";
        const isStatusRead = message?.type === "GET_VAULT_STATUS";
        if (!message || seen.has(message.requestId) || (isLock ? message.generation <= currentGeneration : isBootstrap ? message.generation < currentGeneration : isStatusRead ? message.generation > currentGeneration : message.generation !== currentGeneration)) {
            return { ok: false, requestId: typeof rawMessage?.requestId === "string" ? rawMessage.requestId.slice(0, 64) : "", error: "INVALID_MESSAGE" };
        }
        seen.add(message.requestId);
        if (isLock) {
            prepared = null;
            for (const copy of preparedCopies.values()) clearTimeout(copy.timer);
            preparedCopies.clear();
            invalidateGeneration(message.generation);
        }
        const operationGeneration = getGeneration();
        if (isLock && operationGeneration !== message.generation) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
        const routedMessage = isLock ? { ...message, generation: operationGeneration } : message;
        const handler = handlers?.[message.type];
        if (typeof handler !== "function") return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };

        if (isBootstrap) {
            try {
                const value = await handler(message);
                if (value?.ok !== true || value?.state !== "LOCKED" || value?.generation !== message.generation || getGeneration() !== message.generation) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
                return { protocolVersion: 1, requestId: message.requestId, type: "VAULT_LOCKED", state: "LOCKED", generation: message.generation };
            } catch { return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" }; }
        }

        if (message.type === "PREPARE_VAULT_UNLOCK") {
            if (message.expiresAt <= now() || message.expiresAt > now() + PREPARED_UNLOCK_TTL_MS) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
            const record = { operationId: message.operationId, generation: message.generation, expiresAt: message.expiresAt, vaultId: message.vaultId };
            prepared = record;
            try {
                const value = await handler(message);
                if (prepared !== record || getGeneration() !== record.generation || now() >= record.expiresAt || value?.state !== "PREPARED") {
                    if (prepared === record) prepared = null;
                    return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() };
                }
                record.state = "PREPARED";
                return { protocolVersion: 1, requestId: message.requestId, type: "VAULT_PREPARED", operationId: record.operationId, generation: record.generation, expiresAt: record.expiresAt };
            } catch { if (prepared === record) prepared = null; return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() }; }
        }

        if (message.type === "CANCEL_PREPARED_UNLOCK") {
            if (!prepared || prepared.operationId !== message.operationId || prepared.generation !== message.generation) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
            prepared = null;
            try {
                const value = await handler(message);
                if (getGeneration() !== operationGeneration || value?.ok !== true || value?.state !== "LOCKED") return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() };
                return { protocolVersion: 1, requestId: message.requestId, type: "VAULT_LOCKED", state: "LOCKED", generation: message.generation };
            } catch { return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() }; }
        }

        if (message.type === "UNLOCK_VAULT") {
            const record = prepared;
            if (!record || record.state !== "PREPARED" || record.operationId !== message.operationId || record.generation !== message.generation || message.generation !== getGeneration() || now() >= record.expiresAt) {
                if (record && now() >= record.expiresAt) prepared = null;
                return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
            }
            record.state = "UNLOCKING";
            try {
                const value = await handler(message);
                if (prepared !== record || operationGeneration !== getGeneration() || value?.ok !== true || value?.state !== "UNLOCKED") {
                    if (prepared === record) prepared = null;
                    return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() };
                }
                prepared = null;
                return { protocolVersion: 1, requestId: message.requestId, type: "VAULT_UNLOCKED", state: "UNLOCKED", generation: message.generation };
            } catch { return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() }; }
        }
        if (message.type === "PREPARE_CREDENTIAL_PASSWORD_COPY" || message.type === "PREPARE_SEARCH_PASSWORD_COPY") {
            if (preparedCopies.has(message.operationId)) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
            try {
                const value = await handler(message);
                if (operationGeneration !== getGeneration() || value?.operationId !== message.operationId || value?.generation !== message.generation) {
                    handlers.CANCEL_CREDENTIAL_PASSWORD_COPY?.(message);
                    return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                }
                const copyRecord = { generation: message.generation, timer: null };
                copyRecord.timer = setTimeout(() => {
                    if (preparedCopies.get(message.operationId) !== copyRecord) return;
                    preparedCopies.delete(message.operationId);
                    try { void Promise.resolve(handlers.CANCEL_CREDENTIAL_PASSWORD_COPY({ operationId: message.operationId, generation: copyRecord.generation })).catch(() => {}); } catch {}
                }, pendingCopyTtlMs);
                preparedCopies.set(message.operationId, copyRecord);
                return { protocolVersion: 1, requestId: message.requestId, type: "CREDENTIAL_COPY_PREPARED", operationId: message.operationId, generation: message.generation };
            } catch { return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() }; }
        }
        if (["COMMIT_CREDENTIAL_PASSWORD_COPY", "CANCEL_CREDENTIAL_PASSWORD_COPY"].includes(message.type)) {
            const copyRecord = preparedCopies.get(message.operationId);
            if (copyRecord?.generation !== message.generation) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
            preparedCopies.delete(message.operationId);
            clearTimeout(copyRecord.timer);
            try {
                const value = await handler(message);
                if (operationGeneration !== getGeneration()) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
                if (message.type === "COMMIT_CREDENTIAL_PASSWORD_COPY") return value?.copied === true
                    ? { protocolVersion: 1, requestId: message.requestId, type: "CREDENTIAL_COPIED", operationId: message.operationId, generation: message.generation }
                    : { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() };
                return { protocolVersion: 1, requestId: message.requestId, type: "CREDENTIAL_COPY_CANCELLED", operationId: message.operationId, generation: message.generation };
            } catch { return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() }; }
        }
        try {
            const value = await handler(routedMessage);
            if (message.type !== "LOCK_VAULT" && operationGeneration !== getGeneration()) return { ok: false, requestId: message.requestId, error: "INVALID_MESSAGE" };
            if (message.type === "GET_VAULT_STATUS") {
                const state = value?.state === "UNLOCKED" ? "UNLOCKED" : "LOCKED";
                const status = { protocolVersion: 1, requestId: message.requestId, type: "VAULT_STATUS", state, generation: getGeneration() };
                // O worker MV3 pode reiniciar: é aqui que reaprende qual o cofre aberto (identificador não secreto).
                if (state === "UNLOCKED" && typeof value?.vaultId === "string") status.vaultId = value.vaultId;
                return status;
            }
            if (message.type === "FIND_MATCHING_ENTRIES") {
                if (!Array.isArray(value) || value.length > 1) return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                return { protocolVersion: 1, requestId: message.requestId, type: "MATCHING_ENTRIES", entries: value, generation: getGeneration() };
            }
            if (message.type === "SEARCH_ENTRIES") {
                if (!Array.isArray(value) || value.length > 1) return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                const entries = value.map(match => ({ entryId: match.entryId, name: String(match.name).slice(0, 512), username: String(match.username ?? "").slice(0, 2048), credentialHost: String(match.credentialHost ?? "").slice(0, 253) }));
                return { protocolVersion: 1, requestId: message.requestId, type: "SEARCH_RESULTS", entries, generation: getGeneration() };
            }
            if (message.type === "COMPARE_SAVE_CANDIDATE") {
                if (!Array.isArray(value) || value.length > 1) return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                const matches = value.map(match => ({ entryId: match.entryId, name: String(match.name).slice(0, 512), sameUsername: match.sameUsername === true, samePassword: match.samePassword === true }));
                return { protocolVersion: 1, requestId: message.requestId, type: "SAVE_CANDIDATE_COMPARISON", matches, generation: getGeneration() };
            }
            if (message.type === "ENCRYPT_SAVE_CANDIDATE") {
                if (typeof value?.entryId !== "string" || typeof value.envelope !== "string" || !/^[A-Za-z0-9_-]+$/.test(value.envelope)) return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                return { protocolVersion: 1, requestId: message.requestId, type: "SAVE_CANDIDATE_ENCRYPTED", entryId: value.entryId, envelope: value.envelope, generation: getGeneration() };
            }
            if (message.type === "GET_CREDENTIAL_FOR_FILL") {
                if (!value || value.entryId !== message.entryId || typeof value.username !== "string" || typeof value.password !== "string") return { ok: false, requestId: message.requestId, error: "OPERATION_FAILED" };
                return { protocolVersion: 1, requestId: message.requestId, type: "CREDENTIAL_FOR_FILL", credential: value, generation: getGeneration() };
            }
            if (message.type === "UNLOCK_VAULT") {
                if (value?.ok !== true || value?.state !== "UNLOCKED") {
                    return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() };
                }
                return { protocolVersion: 1, requestId: message.requestId, type: "VAULT_UNLOCKED", state: "UNLOCKED", generation: message.generation };
            }
            return { protocolVersion: 1, requestId: message.requestId, type: "VAULT_LOCKED", state: "LOCKED", generation: message.generation };
        } catch {
            return { protocolVersion: 1, requestId: message.requestId, type: "ERROR", code: "OPERATION_FAILED", generation: getGeneration() };
        }
    };
}

export function isValidWorkerSender(sender, runtime) {
    return isWorkerSender(sender, runtime);
}

export function createOffscreenMessageListener({ runtime, route }) {
    return (message, sender, sendResponse) => {
        if (!isValidWorkerSender(sender, runtime)) return false;
        void route(message, sender).then(sendResponse, () => sendResponse({ ok: false, requestId: "", error: "OPERATION_FAILED" }));
        return true;
    };
}
