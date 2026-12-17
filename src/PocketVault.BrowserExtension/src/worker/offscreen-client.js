// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export function createOffscreenClient({ runtime, offscreen, getGeneration }) {
    const url = runtime.getURL("offscreen/index.html");
    let creation = null;
    async function exists() {
        const contexts = await runtime.getContexts({ contextTypes: ["OFFSCREEN_DOCUMENT"], documentUrls: [url] });
        return Array.isArray(contexts) && contexts.some(context => context.documentUrl === url);
    }
    async function ensure() {
        if (await exists()) return true;
        if (creation) return creation;
        creation = (async () => {
            try { await offscreen.createDocument({ url: "offscreen/index.html", reasons: ["WORKERS", "CLIPBOARD"], justification: "Manter a sessão criptográfica volátil e copiar uma password apenas após pedido explícito do utilizador." }); }
            catch { if (!(await exists())) return false; }
            if (!(await exists())) return false;
            try {
                const result = await runtime.sendMessage({ protocolVersion: 1, requestId: `sync_${crypto.randomUUID()}`, type: "SYNC_LOCKED_GENERATION", generation: getGeneration() });
                if (result?.type === "VAULT_LOCKED" && result.state === "LOCKED" && result.generation === getGeneration()) return true;
            } catch { /* A negociação falhada deixa o contexto sem comandos aceitáveis. */ }
            try { await offscreen.closeDocument(); } catch {}
            return false;
        })();
        try { return await creation; } finally { creation = null; }
    }
    return Object.freeze({
        async exists() { try { return await exists(); } catch { return false; } },
        async send(type, fields = {}, { create = false } = {}) {
            try {
                if (create ? !(await ensure()) : !(await exists())) return { ok: false, state: "LOCKED" };
                if (!(await exists())) return { ok: false, state: "LOCKED" };
                return await runtime.sendMessage({ protocolVersion: 1, requestId: `off_${crypto.randomUUID()}`, type, generation: getGeneration(), ...fields });
            } catch { return { ok: false, state: "LOCKED" }; }
        },
        async close() { try { if (await exists()) await offscreen.closeDocument(); } catch {} }
    });
}
