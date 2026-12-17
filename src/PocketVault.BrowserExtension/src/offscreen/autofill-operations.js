// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { credentialHostOf, credentialMatchesPage, hostsEquivalent } from "../autofill/site-match.js";

function decodeBase64Url(value) {
    if (typeof value !== "string" || value.length < 1 || value.length > 1_400_000 || !/^[A-Za-z0-9_-]+$/.test(value)) {
        throw new Error("INVALID_ENTRY");
    }
    const binary = atob(value.replace(/-/g, "+").replace(/_/g, "/"));
    return Uint8Array.from(binary, character => character.charCodeAt(0));
}

function decodeEntryId(value) {
    if (typeof value !== "string" || !/^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(value)) {
        throw new Error("INVALID_ENTRY");
    }
    return Uint8Array.from(value.replaceAll("-", "").match(/../g), pair => Number.parseInt(pair, 16));
}

function encodeBase64Url(bytes) {
    let binary = "";
    for (const byte of bytes) binary += String.fromCharCode(byte);
    return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/g, "");
}

function requireCurrent(session, generation, getGeneration) {
    if (!session?.isUnlocked) throw new Error("VAULT_LOCKED");
    if (generation !== getGeneration()) throw new Error("OPERATION_STALE");
}

export function createAutofillVaultOperations({ session, getGeneration, copyToClipboard = () => false, now = Date.now, randomId = () => crypto.randomUUID() }) {
    const pendingCopies = new Map();
    const copyTtlMs = 5_000;
    async function decrypt(record, generation) {
        if (!record || typeof record !== "object") throw new Error("INVALID_ENTRY");
        const id = decodeEntryId(record.entryId);
        const envelope = decodeBase64Url(record.envelope);
        try {
            requireCurrent(session, generation, getGeneration);
            const value = await session.decryptEntry(id, envelope);
            requireCurrent(session, generation, getGeneration);
            return value;
        } finally {
            id.fill(0);
            envelope.fill(0);
        }
    }

    return Object.freeze({
        async prepareCredentialPasswordCopy({ entryId, envelope, pageUrl, generation, allowSubdomains = false, operationId }) {
            if (typeof operationId !== "string" || operationId.length < 16 || operationId.length > 64 || pendingCopies.has(operationId)) throw new Error("INVALID_REQUEST");
            let entry = await decrypt({ entryId, envelope }, generation);
            try {
                if (!credentialMatchesPage(entry.url, pageUrl, { allowSubdomains })) throw new Error("NOT_AUTHORIZED");
                requireCurrent(session, generation, getGeneration);
                const pending = { password: entry.password, generation, expiresAt: now() + copyTtlMs, timer: null };
                pending.timer = setTimeout(() => {
                    if (pendingCopies.get(operationId) === pending) {
                        pending.password = "";
                        pendingCopies.delete(operationId);
                    }
                }, copyTtlMs);
                pendingCopies.set(operationId, pending);
                return { operationId, generation };
            } finally {
                if (entry) entry.password = "";
                entry = null;
            }
        },
        // Pesquisa iniciada pelo utilizador no popup: devolve só nome, utilizador e host das entradas que contêm o texto
        // (sem a password). A comparação faz-se aqui, onde a entrada é decifrada; nada é guardado.
        async searchEntries({ entries, query, generation }) {
            if (!Array.isArray(entries) || entries.length > 1 || typeof query !== "string" || query.length < 1 || query.length > 100) throw new Error("INVALID_REQUEST");
            requireCurrent(session, generation, getGeneration);
            const needle = query.trim().toLowerCase();
            const matches = [];
            if (needle.length < 1) return matches;
            for (const record of entries) {
                let entry = await decrypt(record, generation);
                try {
                    const host = credentialHostOf(entry.url);
                    if ([entry.name, entry.username, host].some(value => typeof value === "string" && value.toLowerCase().includes(needle))) {
                        matches.push({ entryId: record.entryId, name: entry.name, username: entry.username, credentialHost: host });
                    }
                } finally { entry = null; }
            }
            requireCurrent(session, generation, getGeneration);
            return matches;
        },
        // Cópia explícita da password de uma entrada encontrada na pesquisa (qualquer site). Só o popup a pede; o ciclo
        // preparar/confirmar/cancelar e o prazo de 5 s são os da cópia normal.
        async prepareSearchPasswordCopy({ entryId, envelope, generation, operationId }) {
            if (typeof operationId !== "string" || operationId.length < 16 || operationId.length > 64 || pendingCopies.has(operationId)) throw new Error("INVALID_REQUEST");
            let entry = await decrypt({ entryId, envelope }, generation);
            try {
                requireCurrent(session, generation, getGeneration);
                const pending = { password: entry.password, generation, expiresAt: now() + copyTtlMs, timer: null };
                pending.timer = setTimeout(() => {
                    if (pendingCopies.get(operationId) === pending) {
                        pending.password = "";
                        pendingCopies.delete(operationId);
                    }
                }, copyTtlMs);
                pendingCopies.set(operationId, pending);
                return { operationId, generation };
            } finally {
                if (entry) entry.password = "";
                entry = null;
            }
        },
        commitCredentialPasswordCopy({ operationId, generation }) {
            const pending = pendingCopies.get(operationId);
            pendingCopies.delete(operationId);
            if (pending) clearTimeout(pending.timer);
            if (!pending || pending.generation !== generation || pending.expiresAt <= now() || !session?.isUnlocked || generation !== getGeneration()) return false;
            const password = pending.password;
            pending.password = "";
            return copyToClipboard(password) === true;
        },
        cancelCredentialPasswordCopy({ operationId }) {
            const pending = pendingCopies.get(operationId);
            if (pending) { clearTimeout(pending.timer); pending.password = ""; }
            pendingCopies.delete(operationId);
        },
        invalidate() {
            for (const pending of pendingCopies.values()) { clearTimeout(pending.timer); pending.password = ""; }
            pendingCopies.clear();
        },
        async findMatchingEntries({ entries, pageUrl, generation, allowSubdomains = false }) {
            if (!Array.isArray(entries) || entries.length > 1 || typeof pageUrl !== "string" || pageUrl.length > 4096) throw new Error("INVALID_REQUEST");
            requireCurrent(session, generation, getGeneration);
            const matches = [];
            for (const record of entries) {
                let entry = await decrypt(record, generation);
                try {
                    if (credentialMatchesPage(entry.url, pageUrl, { allowSubdomains })) {
                        const credentialHost = credentialHostOf(entry.url);
                        const pageHost = new URL(pageUrl).hostname;
                        matches.push({ entryId: record.entryId, name: entry.name, username: entry.username, credentialHost,
                            requiresSubdomainConsent: !hostsEquivalent(credentialHost, pageHost) });
                    }
                } finally { entry = null; }
            }
            requireCurrent(session, generation, getGeneration);
            return matches;
        },
        // Só devolve booleanos e o nome: a password guardada e a candidata nunca saem daqui.
        async compareSaveCandidate({ entries, pageUrl, generation, username, password }) {
            if (!Array.isArray(entries) || entries.length > 1 || typeof pageUrl !== "string" || pageUrl.length > 4096
                || typeof username !== "string" || typeof password !== "string" || password.length < 1) throw new Error("INVALID_REQUEST");
            requireCurrent(session, generation, getGeneration);
            const matches = [];
            for (const record of entries) {
                let entry = await decrypt(record, generation);
                try {
                    if (credentialMatchesPage(entry.url, pageUrl)) {
                        matches.push({ entryId: record.entryId, name: entry.name, sameUsername: entry.username === username, samePassword: entry.password === password });
                    }
                } finally { entry = null; }
            }
            requireCurrent(session, generation, getGeneration);
            return matches;
        },
        // Cifra pelo caminho aceite do BrowserCore (session.encryptEntry). Atualizar só troca a password
        // de uma entrada do mesmo host e do mesmo utilizador; os restantes campos e os membros desconhecidos ficam como estavam.
        async encryptSaveCandidate({ generation, entryId = null, existingEnvelope = null, url, name, username, password, category = "" }) {
            if (typeof password !== "string" || password.length < 1 || typeof url !== "string") throw new Error("INVALID_REQUEST");
            requireCurrent(session, generation, getGeneration);
            const id = entryId === null ? randomId() : entryId.toLowerCase();
            const idBytes = decodeEntryId(id);
            let entry = null;
            let sealed = null;
            try {
                if (entryId === null) {
                    entry = { id, name, username, password, url, notes: "", category: category || null, tags: [], isFavorite: false };
                } else {
                    const previous = await decrypt({ entryId: id, envelope: existingEnvelope }, generation);
                    if (!credentialMatchesPage(previous.url, url) || previous.username !== username) throw new Error("NOT_AUTHORIZED");
                    entry = { id, name: previous.name, username: previous.username, password, url: previous.url, notes: previous.notes,
                        category: previous.category ?? null, tags: [...previous.tags], isFavorite: previous.isFavorite === true };
                }
                requireCurrent(session, generation, getGeneration);
                sealed = await session.encryptEntry(idBytes, entry);
                requireCurrent(session, generation, getGeneration);
                return { entryId: id, envelope: encodeBase64Url(sealed) };
            } finally {
                if (entry) entry.password = "";
                entry = null;
                idBytes.fill(0);
                if (sealed instanceof Uint8Array) sealed.fill(0);
            }
        },
        async getCredentialForFill({ entryId, envelope, pageUrl, generation, allowSubdomains = false }) {
            if (typeof pageUrl !== "string" || pageUrl.length > 4096) throw new Error("INVALID_REQUEST");
            let entry = await decrypt({ entryId, envelope }, generation);
            try {
                if (!credentialMatchesPage(entry.url, pageUrl, { allowSubdomains })) throw new Error("NOT_AUTHORIZED");
                requireCurrent(session, generation, getGeneration);
                return { entryId, username: entry.username, password: entry.password };
            } finally { entry = null; }
        }
    });
}
