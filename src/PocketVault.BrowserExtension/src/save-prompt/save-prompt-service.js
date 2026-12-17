// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { SAVE_PROMPT_TTL_MS, resolveSaveAction } from "./bar-model.js";
import { savePromptSite } from "./site.js";

// Pedido «Guardar password?» no service worker. A password capturada vive só neste Map, em
// memória volátil, até à decisão, expiração (2 min), fecho/navegação do separador, bloqueio ou
// adulteração. Nunca é escrita em storage, devolvida à página/barra, registada ou posta num erro.
export { SAVE_PROMPT_TTL_MS };
const MAX_CANDIDATES = 8;
const MAX_ATTEMPTS = 3;
const KINDS = new Set(["login", "register", "change"]);
const DECISIONS = new Set(["SAVE", "UPDATE", "NOT_NOW", "NEVER", "CLOSE"]);
const CONTENT_TYPES = new Set(["SAVE_CANDIDATE", "SAVE_PROMPT_QUERY", "SAVE_PROMPT_SETTLED", "SAVE_CANDIDATE_DISCARD", "SAVE_PROMPT_TAMPERED", "SAVE_PROMPT_DISMISS"]);
const BAR_TYPES = new Set(["SAVE_PROMPT_CLAIM", "SAVE_PROMPT_DECISION"]);
const LIMITS = Object.freeze({ name: 512, username: 2048, password: 4096, folder: 512 });
const REJECTED = Object.freeze({ ok: false });
// Mensagens que só fazem sentido com a opção ligada: desligá-la pára a captura em separadores já abertos.
const NEEDS_ENABLED = new Set(["SAVE_CANDIDATE", "SAVE_PROMPT_QUERY", "SAVE_PROMPT_SETTLED", "SAVE_PROMPT_CLAIM", "SAVE_PROMPT_DECISION"]);

function exactKeys(message, allowed) {
    return !!message && typeof message === "object" && !Array.isArray(message)
        && Object.keys(message).every(key => allowed.includes(key));
}

// Prova de posse do iframe legítimo: a página pode embutir bar.html (recurso acessível) e passar as verificações de pai,
// mas não conhece este valor de uso único, entregue só ao iframe criado pelo content script.
function newNonce() {
    const bytes = new Uint8Array(16);
    globalThis.crypto.getRandomValues(bytes);
    return Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");
}

export function createSavePromptService({
    runtime, tabs, neverList, getContext, findExisting, writer = null, isExcludedOrigin = () => false, isEnabled = async () => true,
    now = Date.now, setTimeout: schedule = globalThis.setTimeout, clearTimeout: cancel = globalThis.clearTimeout
}) {
    const barUrl = runtime.getURL("save-prompt/bar.html");
    const candidates = new Map();

    function contentSite(sender) {
        if (!sender || sender.id !== runtime.id || sender.frameId !== 0 || !Number.isSafeInteger(sender.tab?.id)) return null;
        if (typeof sender.url !== "string" || sender.url.startsWith("chrome-extension:")) return null;
        const site = savePromptSite(sender.url);
        return site ? { tabId: sender.tab.id, documentId: typeof sender.documentId === "string" ? sender.documentId : null, site } : null;
    }
    function barSender(sender) {
        return !!sender && sender.id === runtime.id && sender.url === barUrl && Number.isSafeInteger(sender.tab?.id)
            && Number.isSafeInteger(sender.frameId) && sender.frameId > 0 && typeof sender.documentId === "string" ? sender : null;
    }
    function discard(tabId) {
        const record = candidates.get(tabId);
        if (!record) return;
        cancel(record.timer);
        record.password = null;
        record.username = null;
        candidates.delete(tabId);
    }
    function take(tabId) {
        const record = candidates.get(tabId);
        if (!record) return null;
        candidates.delete(tabId);
        cancel(record.timer);
        return record;
    }

    async function capture(message, origin) {
        if (!exactKeys(message, ["type", "kind", "username", "password"]) || !KINDS.has(message.kind)
            || typeof message.username !== "string" || message.username.length > LIMITS.username
            || typeof message.password !== "string" || message.password.length < 1 || message.password.length > LIMITS.password) return REJECTED;
        let password = message.password;
        try {
            // Sem caminho de escrita, ou no próprio servidor PocketVault, nenhuma password é retida.
            if (!writer || isExcludedOrigin(origin.site.origin) === true) return { ok: true, state: "IGNORED" };
            if (await neverList.has(origin.site.key)) return { ok: true, state: "IGNORED" };
            const context = await getContext();
            if (context?.mode !== "WEB" || context.authenticated !== true) return { ok: true, state: "IGNORED" };
            const unlocked = context.unlocked === true && typeof context.vaultId === "string";
            discard(origin.tabId);
            while (candidates.size >= MAX_CANDIDATES) discard(candidates.keys().next().value);
            const record = {
                tabId: origin.tabId, documentId: origin.documentId, site: origin.site, kind: message.kind,
                username: message.username, password: unlocked ? password : null, locked: !unlocked,
                vaultId: unlocked ? context.vaultId : null, generation: context.generation ?? null,
                state: "AWAITING_OUTCOME", claimedBy: null, existing: null, attempts: 0, timer: null, readyDocumentId: null, readyOrigin: null, nonce: null
            };
            record.timer = schedule(() => { if (candidates.get(record.tabId) === record) discard(record.tabId); }, SAVE_PROMPT_TTL_MS);
            candidates.set(origin.tabId, record);
            return { ok: true, state: "CAPTURED" };
        } catch { return { ok: false }; }
        finally { password = null; message.password = ""; }
    }

    async function ready(record) {
        if (!record.locked && record.site.https) {
            const result = await findExisting({ vaultId: record.vaultId, pageUrl: record.site.pageUrl, username: record.username, password: record.password });
            if (candidates.get(record.tabId) !== record) return false;
            const matches = Array.isArray(result?.matches) ? result.matches : [];
            const sameUser = matches.filter(match => match?.sameUsername === true && typeof match.entryId === "string");
            if (sameUser.some(match => match.samePassword === true)) return false;
            record.existing = sameUser.length === 1 ? {
                entryId: sameUser[0].entryId, name: typeof sameUser[0].name === "string" ? sameUser[0].name : "",
                envelope: typeof sameUser[0].envelope === "string" ? sameUser[0].envelope : null,
                revision: sameUser[0].revision
            } : null;
        }
        record.state = "READY";
        return true;
    }

    async function show(record, origin, { sameDocument }) {
        if (!record) return { ok: true, show: false };
        if (record.site.site !== origin.site.site) { discard(record.tabId); return { ok: true, show: false }; }
        if (record.state === "READY") {
            // Novo documento do mesmo site (navegação seguinte): repõe a reclamação em vez de deixar o pedido órfão.
            if (sameDocument || origin.documentId === null || origin.documentId === record.readyDocumentId) return { ok: true, show: false };
            record.claimedBy = null;
            record.readyDocumentId = origin.documentId;
            record.readyOrigin = origin.site.origin;
            record.nonce = newNonce();
            return { ok: true, show: true, nonce: record.nonce };
        }
        if (record.state !== "AWAITING_OUTCOME") return { ok: true, show: false };
        if (sameDocument ? record.documentId !== origin.documentId : (record.documentId !== null && record.documentId === origin.documentId)) return { ok: true, show: false };
        try {
            if (!(await ready(record))) { discard(record.tabId); return { ok: true, show: false }; }
            record.readyDocumentId = origin.documentId;
            record.readyOrigin = origin.site.origin;
            record.nonce = newNonce();
            return { ok: true, show: true, nonce: record.nonce };
        } catch { discard(record.tabId); return { ok: true, show: false }; }
    }

    function view(record) {
        return {
            ok: true, state: record.locked ? "LOCKED_NOTICE" : "OFFER", host: record.site.host, kind: record.kind,
            username: record.username ?? "", canUpdate: !record.locked && record.existing !== null,
            suggestedName: record.existing?.name || record.site.host
        };
    }

    function validEdits(edits) {
        if (edits === undefined) return true;
        if (!exactKeys(edits, ["name", "username", "folder"])) return false;
        return Object.entries(edits).every(([key, value]) => typeof value === "string" && value.length <= LIMITS[key]);
    }

    async function decide(message, sender) {
        if (!exactKeys(message, ["type", "decision", "edits"]) || !DECISIONS.has(message.decision) || !validEdits(message.edits)) return REJECTED;
        const current = candidates.get(sender.tab.id);
        if (!current) return { ok: true, state: "EXPIRED" };
        if (current.claimedBy !== sender.documentId) return REJECTED;
        if (message.decision === "UPDATE" && !current.existing) return REJECTED;
        const record = take(sender.tab.id);
        let password = record.password;
        let retained = false;
        record.password = null;
        // Falha de escrita: o pedido continua (só em memória, até ao fim do tempo) para «Tentar novamente»; no máximo 3 tentativas.
        const keepForRetry = () => {
            record.attempts += 1;
            if (record.attempts >= MAX_ATTEMPTS) return { ok: true, state: "FAILED" };
            retained = true;
            record.password = password;
            record.timer = schedule(() => { if (candidates.get(record.tabId) === record) discard(record.tabId); }, SAVE_PROMPT_TTL_MS);
            candidates.set(record.tabId, record);
            return { ok: true, state: "FAILED_RETRY" };
        };
        try {
            if (message.decision === "NOT_NOW" || message.decision === "CLOSE") return { ok: true, state: "DISMISSED" };
            if (message.decision === "NEVER") { await neverList.add(record.site.key); return { ok: true, state: "NEVER_SAVED" }; }
            if (record.locked || password === null) return { ok: true, state: "FAILED" };
            if (!writer) return { ok: true, state: "WRITE_UNAVAILABLE" };
            const context = await getContext();
            if (context?.mode !== "WEB" || context.authenticated !== true || context.unlocked !== true || context.vaultId !== record.vaultId
                || (record.generation !== null && context.generation !== record.generation)) return { ok: true, state: "FAILED" };
            const edits = message.edits ?? {};
            // Repetição depois de uma falha: a escrita anterior pode ter chegado ao servidor sem resposta. Procura-se
            // primeiro; se a mesma credencial já está guardada, é sucesso e não se cria um duplicado.
            if (record.attempts > 0 && record.site.https) {
                let found;
                try { found = await findExisting({ vaultId: record.vaultId, pageUrl: record.site.pageUrl, username: record.username, password }); }
                catch { return keepForRetry(); }
                const sameUser = (Array.isArray(found?.matches) ? found.matches : []).filter(match => match?.sameUsername === true);
                if (sameUser.some(match => match.samePassword === true)) return { ok: true, state: message.decision === "UPDATE" ? "UPDATED" : "SAVED" };
            }
            // Edições que mudam a entrada (utilizador, nome, pasta) tornam «Atualizar» numa entrada nova.
            const update = resolveSaveAction(message.decision, message.edits, { username: record.username, suggestedName: record.existing?.name || record.site.host }) === "UPDATE";
            const result = await writer.save({
                vaultId: record.vaultId, entryId: update ? record.existing.entryId : null,
                existingEnvelope: update ? record.existing.envelope : null, url: `${record.site.origin}/`,
                ...(update && record.existing.revision ? { expectedRevision: record.existing.revision } : {}),
                name: (edits.name ?? "").trim() || record.existing?.name || record.site.host,
                username: edits.username ?? record.username, password, category: edits.folder ?? ""
            });
            if (result?.ok === true) return { ok: true, state: update ? "UPDATED" : "SAVED" };
            return keepForRetry();
        } catch { return { ok: true, state: "FAILED" }; }
        finally { password = null; if (!retained) record.username = null; }
    }

    tabs?.onRemoved?.addListener?.(tabId => discard(tabId));
    tabs?.onUpdated?.addListener?.((tabId, changeInfo) => {
        const record = candidates.get(tabId);
        if (!record || typeof changeInfo?.url !== "string") return;
        if (savePromptSite(changeInfo.url)?.site !== record.site.site) discard(tabId);
    });

    async function enabled() {
        try { return (await isEnabled()) === true; } catch { return false; }
    }
    function invalidateAll() { for (const tabId of [...candidates.keys()]) discard(tabId); }

    async function handleMessage(message, sender) {
        if (!message || typeof message !== "object") return REJECTED;
        if (NEEDS_ENABLED.has(message.type) && !(await enabled())) {
            invalidateAll();
            return REJECTED;
        }
        if (BAR_TYPES.has(message.type)) {
            const bar = barSender(sender);
            if (!bar) return REJECTED;
            if (message.type === "SAVE_PROMPT_DECISION") return decide(message, bar);
            if (!exactKeys(message, ["type", "parentOrigin", "nonce"])) return REJECTED;
            const record = candidates.get(bar.tab.id);
            if (!record || record.state !== "READY") return REJECTED;
            // Sem o nonce de uso único (iframe embutido pela página) rejeita-se sem descartar o pedido legítimo.
            if (typeof record.nonce !== "string" || message.nonce !== record.nonce) return REJECTED;
            // A barra tem de estar embutida no frame de topo, na origem do documento que fez o pedido.
            if (typeof message.parentOrigin !== "string" || message.parentOrigin !== record.readyOrigin
                || (bar.parentFrameId !== undefined && bar.parentFrameId !== 0)
                || (bar.parentDocumentId !== undefined && record.readyDocumentId !== null && bar.parentDocumentId !== record.readyDocumentId)) {
                discard(record.tabId);
                return REJECTED;
            }
            if (record.claimedBy !== null && record.claimedBy !== bar.documentId) { discard(record.tabId); return REJECTED; }
            record.claimedBy = bar.documentId;
            record.nonce = null;
            return view(record);
        }
        if (!CONTENT_TYPES.has(message.type)) return REJECTED;
        const origin = contentSite(sender);
        if (!origin) return REJECTED;
        if (message.type === "SAVE_CANDIDATE") return capture(message, origin);
        if (!exactKeys(message, ["type"])) return REJECTED;
        const record = candidates.get(origin.tabId);
        if (message.type === "SAVE_PROMPT_QUERY") return show(record, origin, { sameDocument: false });
        if (message.type === "SAVE_PROMPT_SETTLED") return show(record, origin, { sameDocument: true });
        discard(origin.tabId);
        return { ok: true, state: "DISMISSED" };
    }

    return Object.freeze({
        handles: message => CONTENT_TYPES.has(message?.type) || BAR_TYPES.has(message?.type),
        handleMessage,
        invalidate: invalidateAll,
        pendingCount: () => candidates.size,
        hasRetainedPassword: () => [...candidates.values()].some(record => typeof record.password === "string")
    });
}
