// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const DEFAULT_LIMITS = Object.freeze({ maxPages: 250, maxBytes: 16_000_000, deadlineMs: 15_000, maxConcurrent: 4 });
const HARD_LIMITS = Object.freeze({ maxPages: 2_000, maxBytes: 64_000_000, deadlineMs: 60_000, maxConcurrent: 8 });

function safePageUrl(value) {
    try {
        const url = new URL(value);
        return url.protocol === "https:" && !url.username && !url.password && !!url.hostname ? url.href : null;
    } catch { return null; }
}

function pageHost(value) {
    try { return new URL(value).hostname; } catch { return ""; }
}

function samePage(tab, expectedUrl, expectedId) {
    return (expectedId === null || tab?.id === expectedId) && safePageUrl(tab.url) === expectedUrl;
}

// Etapas de início de sessão: FULL (utilizador e password), USERNAME (1.ª de duas etapas), PASSWORD (2.ª).
const FILL_STEPS = Object.freeze(["FULL", "USERNAME", "PASSWORD"]);

function boundedLimits(value = {}) {
    const limits = {};
    for (const key of Object.keys(DEFAULT_LIMITS)) {
        const candidate = value[key] ?? DEFAULT_LIMITS[key];
        if (!Number.isSafeInteger(candidate) || candidate < 1) throw new TypeError("INVALID_AUTOFILL_LIMIT");
        limits[key] = Math.min(candidate, HARD_LIMITS[key]);
    }
    return Object.freeze(limits);
}

function abortable(promise, signal) {
    if (signal.aborted) return Promise.reject(new Error("OPERATION_ABORTED"));
    return new Promise((resolve, reject) => {
        const onAbort = () => reject(new Error("OPERATION_ABORTED"));
        signal.addEventListener("abort", onAbort, { once: true });
        Promise.resolve(promise).then(resolve, reject).finally(() => signal.removeEventListener("abort", onAbort));
    });
}

export function createAutofillService({ tabs, scripting, runtime, getGeneration, getVaultStatus, listVaults, listVaultEntryPage, sendOffscreen, now = Date.now, randomId = () => crypto.randomUUID(), limits: requestedLimits }) {
    const limits = boundedLimits(requestedLimits);
    const pending = new Map();
    const activeOperations = new Set();
    const maxPending = 32;
    const pendingTtlMs = 30_000;

    function startOperation(kind, requiredTabId = null) {
        if (activeOperations.size >= limits.maxConcurrent) return null;
        const controller = new AbortController();
        const operation = { kind, controller, pageCount: 0, bytes: 0, tabId: null, requiredTabId, deadline: false, timer: null };
        operation.timer = setTimeout(() => {
            operation.deadline = true;
            controller.abort();
        }, limits.deadlineMs);
        activeOperations.add(operation);
        return operation;
    }

    function finishOperation(operation) {
        clearTimeout(operation.timer);
        activeOperations.delete(operation);
    }

    function ensureCurrent(operation) {
        if (operation.controller.signal.aborted) throw new Error(operation.deadline ? "OPERATION_DEADLINE" : "OPERATION_STALE");
    }

    function bindTab(operation, tabId) { operation.tabId = tabId; }

    async function currentTab(expectedId = null, expectedUrl = null, operation = null) {
        if (operation) ensureCurrent(operation);
        const results = await abortable(tabs.query({ active: true, lastFocusedWindow: true }), operation?.controller.signal ?? new AbortController().signal);
        const tab = results?.[0];
        if (!Number.isSafeInteger(tab?.id) || !safePageUrl(tab.url) || (expectedUrl !== null && !samePage(tab, expectedUrl, expectedId))) return null;
        // Pedido vindo do menu embutido numa página: só vale se esse separador for o ativo da janela focada.
        if (operation && operation.requiredTabId !== null && tab.id !== operation.requiredTabId) return null;
        if (operation) bindTab(operation, tab.id);
        return { id: tab.id, url: safePageUrl(tab.url), pageHost: pageHost(tab.url) };
    }

    async function unlockedGeneration(expectedGeneration = getGeneration(), operation) {
        ensureCurrent(operation);
        if (getGeneration() !== expectedGeneration) return null;
        const status = await abortable(getVaultStatus(), operation.controller.signal);
        ensureCurrent(operation);
        return status?.vaultStatus === "UNLOCKED" && status.generation === expectedGeneration && getGeneration() === expectedGeneration
            ? expectedGeneration : null;
    }

    async function validateVault(vaultId, operation) {
        let responseBytes = 0;
        const vaults = await abortable(listVaults({
            signal: operation.controller.signal,
            onBytesRead: count => { responseBytes = count; }
        }), operation.controller.signal);
        ensureCurrent(operation);
        if (!Number.isSafeInteger(responseBytes) || responseBytes < 0 || responseBytes > limits.maxBytes - operation.bytes) throw new Error("OPERATION_BYTE_LIMIT");
        operation.bytes += responseBytes;
        return Array.isArray(vaults) && vaults.some(vault => vault.vaultId === vaultId);
    }

    async function listPage(vaultId, cursor, operation) {
        ensureCurrent(operation);
        if (operation.pageCount >= limits.maxPages) throw new Error("OPERATION_PAGE_LIMIT");
        operation.pageCount++;
        const page = await abortable(listVaultEntryPage(vaultId, cursor, { signal: operation.controller.signal }), operation.controller.signal);
        ensureCurrent(operation);
        if (!page || !Array.isArray(page.entries) || !Number.isSafeInteger(page.responseBytes) || page.responseBytes < 0
            || page.responseBytes > limits.maxBytes - operation.bytes) throw new Error("OPERATION_BYTE_LIMIT");
        operation.bytes += page.responseBytes;
        return page;
    }

    async function findEnvelope(vaultId, entryId, expectedGeneration, expectedTabId, expectedUrl, operation) {
        let cursor = null;
        const seen = new Set();
        for (;;) {
            ensureCurrent(operation);
            if (getGeneration() !== expectedGeneration || !(await currentTab(expectedTabId, expectedUrl, operation))) throw new Error("OPERATION_STALE");
            const page = await listPage(vaultId, cursor, operation);
            if (getGeneration() !== expectedGeneration || !(await currentTab(expectedTabId, expectedUrl, operation))) throw new Error("OPERATION_STALE");
            const record = page.entries.find(item => item.entryId === entryId);
            if (record) return record;
            cursor = page.nextAfter;
            if (cursor === null) return null;
            if (seen.has(cursor)) throw new Error("INVALID_SERVER_RESPONSE");
            seen.add(cursor);
        }
    }

    async function listMatchingCredentials(vaultId, allowSubdomains = false, { requiredTabId = null } = {}) {
        const operation = startOperation("search", requiredTabId);
        if (!operation) return { state: "ERROR", entries: [], pageHost: "" };
        const requestedGeneration = getGeneration();
        try {
            const active = await currentTab(null, null, operation);
            if (!active) return { state: "UNSUPPORTED_PAGE", entries: [], pageHost: "" };
            const generation = await unlockedGeneration(requestedGeneration, operation);
            if (generation === null) return { state: "LOCKED", entries: [], pageHost: active.pageHost };
            if (!(await validateVault(vaultId, operation))) return { state: "LOCKED", entries: [], pageHost: active.pageHost };
            const matches = [];
            let cursor = null;
            const seen = new Set();
            for (;;) {
                ensureCurrent(operation);
                if (getGeneration() !== generation || !(await currentTab(active.id, active.url, operation)) || await unlockedGeneration(generation, operation) === null) {
                    return { state: "STALE", entries: [], pageHost: active.pageHost };
                }
                const page = await listPage(vaultId, cursor, operation);
                if (getGeneration() !== generation || !(await currentTab(active.id, active.url, operation))) return { state: "STALE", entries: [], pageHost: active.pageHost };
                if (page.entries.length) {
                    const result = await abortable(sendOffscreen("FIND_MATCHING_ENTRIES", {
                        generation, vaultId, pageUrl: active.url, entries: page.entries, allowSubdomains: allowSubdomains === true
                    }), operation.controller.signal);
                    ensureCurrent(operation);
                    if (getGeneration() !== generation || !(await currentTab(active.id, active.url, operation)) || result?.type !== "MATCHING_ENTRIES" || result.generation !== generation) {
                        return { state: "STALE", entries: [], pageHost: active.pageHost };
                    }
                    for (const entry of result.entries) {
                        if (matches.length >= 100) return { state: "READY", entries: matches, pageHost: active.pageHost };
                        if (entry && typeof entry.entryId === "string" && typeof entry.name === "string" && typeof entry.username === "string"
                            && typeof entry.credentialHost === "string" && typeof entry.requiresSubdomainConsent === "boolean") matches.push(entry);
                    }
                }
                cursor = page.nextAfter;
                if (cursor === null) return { state: "READY", entries: matches, pageHost: active.pageHost };
                if (seen.has(cursor)) return { state: "ERROR", entries: [], pageHost: active.pageHost };
                seen.add(cursor);
            }
        } catch (error) {
            return { state: operation.deadline ? "ERROR" : operation.controller.signal.aborted ? "STALE" : "ERROR", entries: [], pageHost: "" };
        } finally { finishOperation(operation); }
    }

    async function fillCredential(vaultId, entryId, allowSubdomains = false, { requiredTabId = null } = {}) {
        const operation = startOperation("fill", requiredTabId);
        if (!operation) return { state: "STALE" };
        const requestedGeneration = getGeneration();
        try {
            const active = await currentTab(null, null, operation);
            if (!active) return { state: "UNSUPPORTED_PAGE" };
            const generation = await unlockedGeneration(requestedGeneration, operation);
            if (generation === null) return { state: "LOCKED" };
            if (!(await validateVault(vaultId, operation))) return { state: "LOCKED" };
            ensureCurrent(operation);
            let injection;
            try {
                injection = await abortable(scripting.executeScript({ target: { tabId: active.id, frameIds: [0] }, files: ["autofill/content-script.js"] }), operation.controller.signal);
            } catch { return { state: "UNSUPPORTED_PAGE" }; }
            if (getGeneration() !== generation || !(await currentTab(active.id, active.url, operation)) || await unlockedGeneration(generation, operation) === null) return { state: "STALE" };
            const topFrame = Array.isArray(injection) ? injection.find(result => result.frameId === 0) : null;
            const documentId = typeof topFrame?.documentId === "string" ? topFrame.documentId : null;
            const operationId = randomId();
            const record = { operationId, vaultId, entryId, allowSubdomains: allowSubdomains === true, tabId: active.id, pageUrl: active.url,
                documentId, generation, expiresAt: now() + pendingTtlMs, parentOperation: operation };
            for (const [key, item] of pending) if (item.expiresAt <= now() || item.generation !== generation) pending.delete(key);
            if (pending.size >= maxPending) pending.delete(pending.keys().next().value);
            pending.set(operationId, record);
            try {
                const response = await abortable(tabs.sendMessage(active.id, { type: "PREPARE_FILL", operationId, tabId: active.id, pageUrl: active.url, documentId },
                    documentId ? { documentId } : { frameId: 0 }), operation.controller.signal);
                if (getGeneration() !== generation || !(await currentTab(active.id, active.url, operation)) || response?.ok !== true) return { state: "STALE" };
                return FILL_STEPS.includes(response.step) ? { state: "FILLED", step: response.step } : { state: "FILLED" };
            } catch { return { state: operation.deadline || operation.controller.signal.aborted ? "STALE" : "NO_LOGIN_FORM" }; }
            finally { pending.delete(operationId); }
        } catch {
            return { state: operation.deadline || operation.controller.signal.aborted ? "STALE" : "STALE" };
        } finally { finishOperation(operation); }
    }

    async function copyCredentialPassword(vaultId, entryId, allowSubdomains = false) {
        const operation = startOperation("clipboard");
        if (!operation) return { state: "STALE" };
        const generation = getGeneration();
        let operationId = null;
        try {
            const active = await currentTab(null, null, operation);
            if (!active) return { state: "UNSUPPORTED_PAGE" };
            if (await unlockedGeneration(generation, operation) === null) return { state: "LOCKED" };
            if (!(await validateVault(vaultId, operation))) return { state: "LOCKED" };
            const envelope = await findEnvelope(vaultId, entryId, generation, active.id, active.url, operation);
            if (!envelope) return { state: "NOT_FOUND" };
            ensureCurrent(operation);
            if (getGeneration() !== generation || !(await currentTab(active.id, active.url, operation))
                || await unlockedGeneration(generation, operation) === null) return { state: "STALE" };
            operationId = randomId();
            const prepared = await abortable(sendOffscreen("PREPARE_CREDENTIAL_PASSWORD_COPY", {
                operationId, generation, vaultId, pageUrl: active.url, entryId, envelope: envelope.envelope, allowSubdomains: allowSubdomains === true
            }), operation.controller.signal);
            ensureCurrent(operation);
            if (prepared?.type !== "CREDENTIAL_COPY_PREPARED" || prepared.operationId !== operationId || prepared.generation !== generation
                || getGeneration() !== generation || !(await currentTab(active.id, active.url, operation))
                || await unlockedGeneration(generation, operation) === null) {
                void sendOffscreen("CANCEL_CREDENTIAL_PASSWORD_COPY", { operationId, generation }).catch(() => {});
                return { state: "STALE" };
            }
            const copied = await abortable(sendOffscreen("COMMIT_CREDENTIAL_PASSWORD_COPY", { operationId, generation }), operation.controller.signal);
            ensureCurrent(operation);
            return copied?.type === "CREDENTIAL_COPIED" && copied.operationId === operationId && copied.generation === generation
                && getGeneration() === generation ? { state: "COPIED" } : { state: "STALE" };
        } catch {
            if (operationId) void sendOffscreen("CANCEL_CREDENTIAL_PASSWORD_COPY", { operationId, generation }).catch(() => {});
            return { state: operation.deadline || operation.controller.signal.aborted ? "STALE" : "ERROR" };
        } finally { finishOperation(operation); }
    }

    // Pesquisa em todo o cofre, pedida pelo utilizador no popup. Não depende do separador aberto: só devolve nome,
    // utilizador e host (nunca a password), no máximo `maxResults`, e pára à primeira falha ou ao bloquear.
    async function searchCredentials(vaultId, query, { maxResults = 30 } = {}) {
        const operation = startOperation("search");
        if (!operation) return { state: "ERROR", entries: [], truncated: false };
        const requestedGeneration = getGeneration();
        try {
            const generation = await unlockedGeneration(requestedGeneration, operation);
            if (generation === null) return { state: "LOCKED", entries: [], truncated: false };
            if (!(await validateVault(vaultId, operation))) return { state: "LOCKED", entries: [], truncated: false };
            const found = [];
            let cursor = null;
            const seen = new Set();
            for (;;) {
                ensureCurrent(operation);
                if (getGeneration() !== generation) return { state: "STALE", entries: [], truncated: false };
                const page = await listPage(vaultId, cursor, operation);
                if (getGeneration() !== generation) return { state: "STALE", entries: [], truncated: false };
                if (page.entries.length) {
                    const result = await abortable(sendOffscreen("SEARCH_ENTRIES", { generation, vaultId, query, entries: page.entries }), operation.controller.signal);
                    ensureCurrent(operation);
                    if (getGeneration() !== generation || result?.type !== "SEARCH_RESULTS" || result.generation !== generation) return { state: "STALE", entries: [], truncated: false };
                    for (const entry of result.entries) {
                        if (found.length >= maxResults) return { state: "READY", entries: found, truncated: true };
                        if (entry && typeof entry.entryId === "string" && typeof entry.name === "string" && typeof entry.username === "string" && typeof entry.credentialHost === "string") found.push(entry);
                    }
                }
                cursor = page.nextAfter;
                if (cursor === null) return { state: "READY", entries: found, truncated: false };
                if (seen.has(cursor)) return { state: "ERROR", entries: [], truncated: false };
                seen.add(cursor);
            }
        } catch {
            return { state: operation.controller.signal.aborted && !operation.deadline ? "STALE" : "ERROR", entries: [], truncated: false };
        } finally { finishOperation(operation); }
    }

    async function findEnvelopeAny(vaultId, entryId, generation, operation) {
        let cursor = null;
        const seen = new Set();
        for (;;) {
            ensureCurrent(operation);
            if (getGeneration() !== generation) throw new Error("OPERATION_STALE");
            const page = await listPage(vaultId, cursor, operation);
            if (getGeneration() !== generation) throw new Error("OPERATION_STALE");
            const record = page.entries.find(item => item.entryId === entryId);
            if (record) return record;
            cursor = page.nextAfter;
            if (cursor === null) return null;
            if (seen.has(cursor)) throw new Error("INVALID_SERVER_RESPONSE");
            seen.add(cursor);
        }
    }

    // Copia a password de uma entrada escolhida na pesquisa (qualquer site). A área de transferência é limpa pelo
    // mesmo mecanismo da cópia normal; a password nunca chega ao worker nem ao popup.
    async function copySearchPassword(vaultId, entryId) {
        const operation = startOperation("clipboard");
        if (!operation) return { state: "STALE" };
        const generation = getGeneration();
        let operationId = null;
        try {
            if (await unlockedGeneration(generation, operation) === null) return { state: "LOCKED" };
            if (!(await validateVault(vaultId, operation))) return { state: "LOCKED" };
            const envelope = await findEnvelopeAny(vaultId, entryId, generation, operation);
            if (!envelope) return { state: "NOT_FOUND" };
            operationId = randomId();
            const prepared = await abortable(sendOffscreen("PREPARE_SEARCH_PASSWORD_COPY", { operationId, generation, vaultId, entryId, envelope: envelope.envelope }), operation.controller.signal);
            ensureCurrent(operation);
            if (prepared?.type !== "CREDENTIAL_COPY_PREPARED" || prepared.operationId !== operationId || prepared.generation !== generation
                || getGeneration() !== generation || await unlockedGeneration(generation, operation) === null) {
                void sendOffscreen("CANCEL_CREDENTIAL_PASSWORD_COPY", { operationId, generation }).catch(() => {});
                return { state: "STALE" };
            }
            const copied = await abortable(sendOffscreen("COMMIT_CREDENTIAL_PASSWORD_COPY", { operationId, generation }), operation.controller.signal);
            ensureCurrent(operation);
            return copied?.type === "CREDENTIAL_COPIED" && copied.operationId === operationId && copied.generation === generation
                && getGeneration() === generation ? { state: "COPIED" } : { state: "STALE" };
        } catch {
            if (operationId) void sendOffscreen("CANCEL_CREDENTIAL_PASSWORD_COPY", { operationId, generation }).catch(() => {});
            return { state: operation.deadline || operation.controller.signal.aborted ? "STALE" : "ERROR" };
        } finally { finishOperation(operation); }
    }

    async function handleContentReady(message, sender) {
        const record = pending.get(message?.operationId);
        const step = message?.step === undefined ? "FULL" : message.step;
        if (!FILL_STEPS.includes(step)) return { ok: false };
        if (!record || record.expiresAt <= now() || record.generation !== getGeneration()
            || sender?.id !== runtime.id || sender?.tab?.id !== record.tabId || sender?.frameId !== 0
            || sender?.url !== record.pageUrl || (record.documentId && sender?.documentId !== record.documentId)) return { ok: false };
        pending.delete(record.operationId);
        const operation = startOperation("credential");
        if (!operation) return { ok: false };
        bindTab(operation, record.tabId);
        const abortWithParent = () => operation.controller.abort();
        record.parentOperation.controller.signal.addEventListener("abort", abortWithParent, { once: true });
        try {
            if (!(await currentTab(record.tabId, record.pageUrl, operation)) || await unlockedGeneration(record.generation, operation) === null) return { ok: false };
            const envelope = await findEnvelope(record.vaultId, record.entryId, record.generation, record.tabId, record.pageUrl, operation);
            if (!envelope || !(await currentTab(record.tabId, record.pageUrl, operation)) || await unlockedGeneration(record.generation, operation) === null) return { ok: false };
            const result = await abortable(sendOffscreen("GET_CREDENTIAL_FOR_FILL", {
                generation: record.generation, vaultId: record.vaultId, pageUrl: record.pageUrl,
                entryId: record.entryId, envelope: envelope.envelope, allowSubdomains: record.allowSubdomains
            }), operation.controller.signal);
            ensureCurrent(operation);
            if (getGeneration() !== record.generation || !(await currentTab(record.tabId, record.pageUrl, operation))
                || await unlockedGeneration(record.generation, operation) === null || result?.type !== "CREDENTIAL_FOR_FILL"
                || result.generation !== record.generation || result.credential?.entryId !== record.entryId) return { ok: false };
            // Mínimo necessário: na 1.ª etapa a password não sai do worker; na 2.ª o utilizador não é repetido.
            return { ok: true, operationId: record.operationId, pageUrl: record.pageUrl,
                username: step === "PASSWORD" ? "" : result.credential.username, password: step === "USERNAME" ? "" : result.credential.password };
        } catch { return { ok: false }; }
        finally {
            record.parentOperation.controller.signal.removeEventListener("abort", abortWithParent);
            finishOperation(operation);
        }
    }

    function abortForTab(tabId) {
        for (const operation of activeOperations) if (operation.tabId === tabId) operation.controller.abort();
        for (const [key, item] of pending) if (item.tabId === tabId) pending.delete(key);
    }

    tabs.onUpdated?.addListener?.((tabId, changeInfo) => { if (changeInfo?.url || changeInfo?.status === "loading") abortForTab(tabId); });
    tabs.onRemoved?.addListener?.(tabId => abortForTab(tabId));
    tabs.onActivated?.addListener?.(activeInfo => {
        for (const operation of activeOperations) if (operation.tabId !== null && operation.tabId !== activeInfo?.tabId) operation.controller.abort();
    });

    return Object.freeze({
        listMatchingCredentials,
        fillCredential,
        copyCredentialPassword,
        searchCredentials,
        copySearchPassword,
        handleContentReady,
        invalidate() {
            pending.clear();
            for (const operation of activeOperations) operation.controller.abort();
        }
    });
}
