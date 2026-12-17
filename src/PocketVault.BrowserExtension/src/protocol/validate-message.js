// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    INLINE_MENU_MESSAGE_TYPES, INLINE_PASSWORD_MAX, INLINE_PASSWORD_MIN, MAX_GENERATION, MAX_HEADER_LENGTH, MAX_OPERATION_ID_LENGTH, MAX_PASSWORD_LENGTH, MAX_REQUEST_ID_LENGTH, MIN_OPERATION_ID_LENGTH,
    POPUP_MESSAGE_TYPES, PROTOCOL_VERSION, WORKER_MESSAGE_TYPES
} from "./messages.js";

function validBase(message, typeSet, payloadFields) {
    if (!message || typeof message !== "object" || Array.isArray(message)) return false;
    if (!Number.isSafeInteger(message.protocolVersion) || message.protocolVersion !== PROTOCOL_VERSION) return false;
    if (typeof message.requestId !== "string" || message.requestId.length < 1 || message.requestId.length > MAX_REQUEST_ID_LENGTH) return false;
    if (!typeSet.includes(message.type)) return false;
    const fields = new Set(["protocolVersion", "requestId", "type", ...payloadFields]);
    return Object.keys(message).every((key) => fields.has(key));
}

function validGeneration(message) {
    return message.generation === undefined || (Number.isSafeInteger(message.generation) && message.generation >= 0 && message.generation <= MAX_GENERATION);
}

function validOperationId(value) {
    return typeof value === "string" && value.length >= MIN_OPERATION_ID_LENGTH && value.length <= MAX_OPERATION_ID_LENGTH && /^[A-Za-z0-9_-]+$/.test(value);
}

function validVaultId(value) {
    return typeof value === "string" && /^[A-Za-z0-9_-]{1,128}$/.test(value);
}

function validEntryId(value) {
    return typeof value === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(value);
}

function validEntryRecords(value) {
    return Array.isArray(value) && value.length <= 1 && value.every(entry => entry && typeof entry === "object"
        && validEntryId(entry.entryId) && typeof entry.envelope === "string" && entry.envelope.length > 0
        && entry.envelope.length <= 1_400_000 && /^[A-Za-z0-9_-]+$/.test(entry.envelope));
}

function validHttpsPage(value) {
    if (typeof value !== "string" || value.length > 4096) return false;
    try { const url = new URL(value); return url.protocol === "https:" && !!url.hostname && !url.username && !url.password; } catch { return false; }
}

// Destino de uma entrada nova: HTTPS, ou HTTP só em loopback (ensaios locais).
function validSaveUrl(value) {
    if (typeof value !== "string" || value.length > 4096) return false;
    try {
        const url = new URL(value);
        if (!url.hostname || url.username || url.password) return false;
        return url.protocol === "https:" || (url.protocol === "http:" && ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname));
    } catch { return false; }
}

function boundedText(value, minimum, maximum) {
    return typeof value === "string" && value.length >= minimum && value.length <= maximum;
}

function exactPopupSender(sender, runtime) {
    return !!sender && sender.id === runtime?.id && sender.url === runtime.getURL("popup/index.html") && sender.tab === undefined;
}

// Menu do ícone nos campos: documento inline/menu.html embutido (frame não-topo) num separador. O browser indica o
// separador e o frame; a página não consegue falsificar sender.url.
export function exactInlineMenuSender(sender, runtime) {
    // O tipo de formulário viaja no fragmento do URL (#login / #register): só estes três URLs exatos são aceites.
    const menuUrl = !!sender && !!runtime?.getURL ? runtime.getURL("inline/menu.html") : null;
    return !!sender && sender.id === runtime?.id && menuUrl !== null && [menuUrl, `${menuUrl}#login`, `${menuUrl}#register`].includes(sender.url)
        && Number.isSafeInteger(sender.tab?.id) && Number.isSafeInteger(sender.frameId) && sender.frameId > 0;
}

function exactWorkerSender(sender, runtime) {
    return !!sender && sender.id === runtime?.id && sender.url === runtime.getURL("worker/index.js") && sender.tab === undefined;
}

export function validatePopupMessage(message, sender, runtime) {
    if (!exactPopupSender(sender, runtime)) return null;
    return validateClientMessage(message);
}

// Mensagens do menu inline: subconjunto estreito dos pedidos do popup, mais a entrega de uma password gerada.
export function validateInlineMenuMessage(message, sender, runtime) {
    if (!exactInlineMenuSender(sender, runtime) || !INLINE_MENU_MESSAGE_TYPES.includes(message?.type)) return null;
    if (message.type === "INLINE_FILL_PASSWORD") {
        if (!validBase(message, INLINE_MENU_MESSAGE_TYPES, ["password"]) || typeof message.password !== "string"
            || message.password.length < INLINE_PASSWORD_MIN || message.password.length > INLINE_PASSWORD_MAX) return null;
        return { protocolVersion: PROTOCOL_VERSION, requestId: message.requestId, type: message.type, password: message.password };
    }
    return validateClientMessage(message, INLINE_MENU_MESSAGE_TYPES);
}

function validateClientMessage(message, typeSet = POPUP_MESSAGE_TYPES) {
    const schemas = {
        GET_STATUS: [], GET_VAULT_STATUS: [], LIST_VAULTS: [], AUTH_START: [], AUTH_COMPLETE: ["operationId", "redirectUrl"], AUTH_CANCEL: ["operationId"], AUTH_LOGOUT: ["generation"], LOCK: ["generation"], GET_VAULT_MODE: [], SELECT_VAULT_MODE: ["mode"],
        LIST_MATCHING_CREDENTIALS: ["vaultId", "allowSubdomains"], FILL_CREDENTIAL: ["vaultId", "entryId", "allowSubdomains"], COPY_CREDENTIAL_PASSWORD: ["vaultId", "entryId", "allowSubdomains"],
        SEARCH_CREDENTIALS: ["vaultId", "query"], COPY_SEARCH_PASSWORD: ["vaultId", "entryId"],
        PREPARE_VAULT_UNLOCK: ["vaultId"], CANCEL_PREPARED_UNLOCK: ["operationId", "generation"],
        VAULT_UNLOCK: ["operationId", "password", "generation"],
        SAVE_PROMPT_SETTINGS: [], SAVE_PROMPT_SET_ENABLED: ["enabled"], SAVE_PROMPT_NEVER_REMOVE: ["host"],
        INLINE_ICON_SETTINGS: [], INLINE_ICON_SET_ENABLED: ["enabled"]
    };
    const fields = schemas[message?.type];
    if (!fields || !validBase(message, typeSet, fields) || !validGeneration(message)) return null;
    if (["LOCK", "AUTH_LOGOUT", "VAULT_UNLOCK", "CANCEL_PREPARED_UNLOCK"].includes(message.type) && message.generation === undefined) return null;
    if (message.type === "PREPARE_VAULT_UNLOCK" && !validVaultId(message.vaultId)) return null;
    if (["VAULT_UNLOCK", "CANCEL_PREPARED_UNLOCK"].includes(message.type) && !validOperationId(message.operationId)) return null;
    if (["AUTH_COMPLETE", "AUTH_CANCEL"].includes(message.type) && message.operationId !== undefined && !validOperationId(message.operationId)) return null;
    if (message.type === "AUTH_COMPLETE" && (typeof message.redirectUrl !== "string" || message.redirectUrl.length < 1 || message.redirectUrl.length > 4096)) return null;
    if (message.type === "VAULT_UNLOCK" && (typeof message.password !== "string" || message.password.length < 1 || message.password.length > MAX_PASSWORD_LENGTH)) return null;
    if (message.type === "SELECT_VAULT_MODE" && !["WEB", "DESKTOP"].includes(message.mode)) return null;
    if (["SAVE_PROMPT_SET_ENABLED", "INLINE_ICON_SET_ENABLED"].includes(message.type) && typeof message.enabled !== "boolean") return null;
    if (message.type === "SAVE_PROMPT_NEVER_REMOVE" && !(boundedText(message.host, 1, 253) && /^(?:[a-z0-9.-]+|\[::1\])$/.test(message.host))) return null;
    if (["LIST_MATCHING_CREDENTIALS", "FILL_CREDENTIAL", "COPY_CREDENTIAL_PASSWORD", "SEARCH_CREDENTIALS", "COPY_SEARCH_PASSWORD"].includes(message.type) && !validVaultId(message.vaultId)) return null;
    if (message.type === "SEARCH_CREDENTIALS" && !boundedText(message.query, 1, 100)) return null;
    if (message.type === "COPY_SEARCH_PASSWORD" && !validEntryId(message.entryId)) return null;
    if (["LIST_MATCHING_CREDENTIALS", "FILL_CREDENTIAL", "COPY_CREDENTIAL_PASSWORD"].includes(message.type) && message.allowSubdomains !== undefined && typeof message.allowSubdomains !== "boolean") return null;
    if (["FILL_CREDENTIAL", "COPY_CREDENTIAL_PASSWORD"].includes(message.type) && !validEntryId(message.entryId)) return null;
    if (!["LOCK", "AUTH_LOGOUT", "VAULT_UNLOCK", "CANCEL_PREPARED_UNLOCK"].includes(message.type) && message.generation !== undefined) return null;
    const result = { protocolVersion: PROTOCOL_VERSION, requestId: message.requestId, type: message.type };
    if (message.type === "PREPARE_VAULT_UNLOCK") result.vaultId = message.vaultId;
    if (["AUTH_COMPLETE", "AUTH_CANCEL"].includes(message.type) && message.operationId !== undefined) result.operationId = message.operationId;
    if (message.type === "AUTH_COMPLETE") result.redirectUrl = message.redirectUrl;
    if (message.type === "VAULT_UNLOCK") Object.assign(result, { operationId: message.operationId, password: message.password });
    if (message.type === "CANCEL_PREPARED_UNLOCK") result.operationId = message.operationId;
    if (message.type === "SELECT_VAULT_MODE") result.mode = message.mode;
    if (["SAVE_PROMPT_SET_ENABLED", "INLINE_ICON_SET_ENABLED"].includes(message.type)) result.enabled = message.enabled;
    if (message.type === "SAVE_PROMPT_NEVER_REMOVE") result.host = message.host;
    if (["LIST_MATCHING_CREDENTIALS", "FILL_CREDENTIAL", "COPY_CREDENTIAL_PASSWORD"].includes(message.type)) {
        result.vaultId = message.vaultId;
        result.allowSubdomains = message.allowSubdomains === true;
    }
    if (["FILL_CREDENTIAL", "COPY_CREDENTIAL_PASSWORD"].includes(message.type)) result.entryId = message.entryId;
    if (message.type === "SEARCH_CREDENTIALS") Object.assign(result, { vaultId: message.vaultId, query: message.query });
    if (message.type === "COPY_SEARCH_PASSWORD") Object.assign(result, { vaultId: message.vaultId, entryId: message.entryId });
    if (message.generation !== undefined) result.generation = message.generation;
    return result;
}

export function validateWorkerMessage(message, sender, runtime) {
    if (!exactWorkerSender(sender, runtime)) return null;
    const schemas = {
        GET_VAULT_STATUS: ["generation"],
        SYNC_LOCKED_GENERATION: ["generation"],
        PREPARE_VAULT_UNLOCK: ["generation", "operationId", "expiresAt", "vaultId", "header"],
        CANCEL_PREPARED_UNLOCK: ["generation", "operationId"],
        UNLOCK_VAULT: ["generation", "operationId", "password"],
        LOCK_VAULT: ["generation"],
        FIND_MATCHING_ENTRIES: ["generation", "vaultId", "pageUrl", "entries", "allowSubdomains"],
        GET_CREDENTIAL_FOR_FILL: ["generation", "vaultId", "pageUrl", "entryId", "envelope", "allowSubdomains"],
        PREPARE_CREDENTIAL_PASSWORD_COPY: ["generation", "operationId", "vaultId", "pageUrl", "entryId", "envelope", "allowSubdomains"],
        SEARCH_ENTRIES: ["generation", "vaultId", "query", "entries"],
        PREPARE_SEARCH_PASSWORD_COPY: ["generation", "operationId", "vaultId", "entryId", "envelope"],
        COMMIT_CREDENTIAL_PASSWORD_COPY: ["generation", "operationId"],
        CANCEL_CREDENTIAL_PASSWORD_COPY: ["generation", "operationId"],
        COMPARE_SAVE_CANDIDATE: ["generation", "vaultId", "pageUrl", "entries", "username", "password"],
        ENCRYPT_SAVE_CANDIDATE: ["generation", "vaultId", "entryId", "existingEnvelope", "url", "name", "username", "password", "category"]
    };
    const fields = schemas[message?.type];
    if (!fields || !validBase(message, WORKER_MESSAGE_TYPES, fields) || !validGeneration(message) || !Number.isSafeInteger(message.generation)) return null;
    if (["PREPARE_VAULT_UNLOCK", "CANCEL_PREPARED_UNLOCK", "UNLOCK_VAULT", "PREPARE_CREDENTIAL_PASSWORD_COPY", "PREPARE_SEARCH_PASSWORD_COPY", "COMMIT_CREDENTIAL_PASSWORD_COPY", "CANCEL_CREDENTIAL_PASSWORD_COPY"].includes(message.type) && !validOperationId(message.operationId)) return null;
    if (message.type === "PREPARE_VAULT_UNLOCK" && (!validVaultId(message.vaultId) || typeof message.header !== "string" || message.header.length < 1 || message.header.length > MAX_HEADER_LENGTH || !Number.isSafeInteger(message.expiresAt))) return null;
    if (message.type === "UNLOCK_VAULT" && (typeof message.password !== "string" || message.password.length < 1 || message.password.length > MAX_PASSWORD_LENGTH)) return null;
    if (["FIND_MATCHING_ENTRIES", "GET_CREDENTIAL_FOR_FILL", "PREPARE_CREDENTIAL_PASSWORD_COPY"].includes(message.type) && (!validVaultId(message.vaultId) || !validHttpsPage(message.pageUrl))) return null;
    if (["FIND_MATCHING_ENTRIES", "GET_CREDENTIAL_FOR_FILL", "PREPARE_CREDENTIAL_PASSWORD_COPY"].includes(message.type) && message.allowSubdomains !== undefined && typeof message.allowSubdomains !== "boolean") return null;
    if (message.type === "FIND_MATCHING_ENTRIES" && !validEntryRecords(message.entries)) return null;
    if (message.type === "SEARCH_ENTRIES" && (!validVaultId(message.vaultId) || !validEntryRecords(message.entries) || !boundedText(message.query, 1, 100))) return null;
    if (message.type === "PREPARE_SEARCH_PASSWORD_COPY" && (!validVaultId(message.vaultId) || !validEntryId(message.entryId) || !validEntryRecords([{ entryId: message.entryId, envelope: message.envelope }]))) return null;
    if (["GET_CREDENTIAL_FOR_FILL", "PREPARE_CREDENTIAL_PASSWORD_COPY"].includes(message.type) && (!validEntryId(message.entryId) || !validEntryRecords([{ entryId: message.entryId, envelope: message.envelope }]))) return null;
    if (message.type === "COMPARE_SAVE_CANDIDATE" && (!validVaultId(message.vaultId) || !validHttpsPage(message.pageUrl) || !validEntryRecords(message.entries)
        || !boundedText(message.username, 0, 2048) || !boundedText(message.password, 1, MAX_PASSWORD_LENGTH))) return null;
    if (message.type === "ENCRYPT_SAVE_CANDIDATE") {
        if (!validVaultId(message.vaultId) || !validSaveUrl(message.url) || !boundedText(message.name, 1, 512) || !boundedText(message.username, 0, 2048)
            || !boundedText(message.password, 1, MAX_PASSWORD_LENGTH) || !boundedText(message.category, 0, 512)) return null;
        if ((message.entryId === undefined) !== (message.existingEnvelope === undefined)) return null;
        if (message.entryId !== undefined && !validEntryRecords([{ entryId: message.entryId, envelope: message.existingEnvelope }])) return null;
    }
    const result = { protocolVersion: PROTOCOL_VERSION, requestId: message.requestId, type: message.type, generation: message.generation };
    if (message.type === "COMPARE_SAVE_CANDIDATE") Object.assign(result, {
        vaultId: message.vaultId, pageUrl: message.pageUrl, username: message.username, password: message.password,
        entries: message.entries.map(entry => ({ entryId: entry.entryId, envelope: entry.envelope }))
    });
    if (message.type === "ENCRYPT_SAVE_CANDIDATE") {
        Object.assign(result, { vaultId: message.vaultId, url: message.url, name: message.name, username: message.username, password: message.password, category: message.category });
        if (message.entryId !== undefined) Object.assign(result, { entryId: message.entryId, existingEnvelope: message.existingEnvelope });
    }
    if (message.type === "PREPARE_VAULT_UNLOCK") Object.assign(result, { operationId: message.operationId, expiresAt: message.expiresAt, vaultId: message.vaultId, header: message.header });
    if (["CANCEL_PREPARED_UNLOCK", "UNLOCK_VAULT"].includes(message.type)) result.operationId = message.operationId;
    if (message.type === "UNLOCK_VAULT") result.password = message.password;
    if (["FIND_MATCHING_ENTRIES", "GET_CREDENTIAL_FOR_FILL", "PREPARE_CREDENTIAL_PASSWORD_COPY"].includes(message.type)) Object.assign(result, { vaultId: message.vaultId, pageUrl: message.pageUrl, allowSubdomains: message.allowSubdomains === true });
    if (message.type === "SEARCH_ENTRIES") Object.assign(result, { vaultId: message.vaultId, query: message.query, entries: message.entries.map(entry => ({ entryId: entry.entryId, envelope: entry.envelope })) });
    if (message.type === "PREPARE_SEARCH_PASSWORD_COPY") Object.assign(result, { vaultId: message.vaultId, entryId: message.entryId, envelope: message.envelope });
    if (message.type === "FIND_MATCHING_ENTRIES") result.entries = message.entries.map(entry => ({ entryId: entry.entryId, envelope: entry.envelope }));
    if (["GET_CREDENTIAL_FOR_FILL", "PREPARE_CREDENTIAL_PASSWORD_COPY"].includes(message.type)) Object.assign(result, { entryId: message.entryId, envelope: message.envelope });
    if (["PREPARE_CREDENTIAL_PASSWORD_COPY", "PREPARE_SEARCH_PASSWORD_COPY", "COMMIT_CREDENTIAL_PASSWORD_COPY", "CANCEL_CREDENTIAL_PASSWORD_COPY"].includes(message.type)) result.operationId = message.operationId;
    return result;
}

export function isWorkerSender(sender, runtime) {
    return exactWorkerSender(sender, runtime);
}
