// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { exactInlineMenuSender } from "../protocol/validate-message.js";

// Reivindicação do menu do ícone (ADR-0107, revisão de segurança M1). inline/menu.html é um recurso acessível: uma
// página HTTPS pode embuti-lo por si. Por isso o worker só serve um iframe de menu que o content script desse
// separador abriu, depois de um clique confiável: o content script regista um nonce (canal runtime, invisível à
// página), entrega-o ao iframe por postMessage dirigido à origem da extensão, e o iframe prova-o com HELLO. Só então
// o worker associa (separador, frame, documento) ao menu, uma única vez. Um iframe embutido pela página nunca o conhece.
export const INLINE_MENU_CONTROL_TYPES = Object.freeze(["INLINE_MENU_CLAIM", "INLINE_MENU_HELLO"]);
const CLAIM_TTL_MS = 10_000;
const BOUND_TTL_MS = 130_000;
const NONCE = /^[A-Za-z0-9-]{16,64}$/;
const KINDS = ["login", "register"];

function pageUrl(value) {
    try {
        const url = new URL(value);
        return !url.username && !url.password && (url.protocol === "https:" || (url.protocol === "http:" && ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname)));
    } catch { return false; }
}

export function createInlineMenuClaims({ runtime, now = () => Date.now() }) {
    const claims = new Map();
    const bound = new Map();
    const fail = message => ({ ok: false, requestId: typeof message?.requestId === "string" ? message.requestId.slice(0, 64) : "" });
    function sweep() {
        const at = now();
        for (const [tabId, claim] of claims) if (claim.expires <= at) claims.delete(tabId);
        for (const [tabId, entry] of bound) if (entry.expires <= at) bound.delete(tabId);
    }
    return Object.freeze({
        handles: message => INLINE_MENU_CONTROL_TYPES.includes(message?.type),
        handle(message, sender) {
            sweep();
            const nonce = message?.nonce;
            if (typeof nonce !== "string" || !NONCE.test(nonce)) return fail(message);
            if (message.type === "INLINE_MENU_CLAIM") {
                // Só o content script do separador (frame de topo, página HTTPS ou loopback): nunca a extensão nem um subframe.
                if (sender?.id !== runtime?.id || !Number.isSafeInteger(sender.tab?.id) || sender.frameId !== 0 || typeof sender.documentId !== "string"
                    || !pageUrl(sender.url) || !KINDS.includes(message.kind)) return fail(message);
                bound.delete(sender.tab.id);
                claims.set(sender.tab.id, { nonce, kind: message.kind, topDocumentId: sender.documentId, expires: now() + CLAIM_TTL_MS });
                return { ok: true, requestId: message.requestId };
            }
            if (!exactInlineMenuSender(sender, runtime) || typeof sender.documentId !== "string") return fail(message);
            const claim = claims.get(sender.tab.id);
            const fragment = String(sender.url).split("#")[1] ?? "";
            if (!claim || claim.nonce !== nonce || claim.kind !== fragment) return fail(message);
            claims.delete(sender.tab.id);
            bound.set(sender.tab.id, { frameId: sender.frameId, documentId: sender.documentId, kind: claim.kind, topDocumentId: claim.topDocumentId, expires: now() + BOUND_TTL_MS });
            return { ok: true, requestId: message.requestId };
        },
        // Devolve a associação do menu legítimo para este remetente (ou null).
        binding(source) {
            sweep();
            const entry = bound.get(source?.tabId);
            return entry && entry.frameId === source.frameId && typeof source.documentId === "string" && entry.documentId === source.documentId ? entry : null;
        },
        release(tabId) { claims.delete(tabId); bound.delete(tabId); }
    });
}
