// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export class AdminApiError extends Error {
    constructor(status, code = "request-failed") { super(code); this.status = status; this.code = code; }
}

// A chave vive apenas nesta instância; repetir um pedido ambíguo reutiliza o mesmo corpo e chave.
export class AdminApi {
    constructor(fetcher = globalThis.fetch.bind(globalThis), uuid = () => crypto.randomUUID()) {
        this.fetcher = fetcher; this.uuid = uuid; this.token = null; this.pending = new Map();
    }
    clear() { this.token = null; this.pending.clear(); }
    async antiforgery() {
        const result = await this.request("/auth/antiforgery");
        if (!result?.requestToken) throw new AdminApiError(503);
        this.token = result.requestToken;
    }
    async downloadCsv(path) {
        const fileName = path.startsWith('/feedback/export?') ? 'pocketvault-feedback.csv' : path.startsWith('/kpis/export?') ? 'pocketvault-kpis.csv' : null;
        if (!fileName) throw new TypeError('Invalid export path.');
        let response;
        try { response = await this.fetcher(`/api/admin${path}`, { credentials:'same-origin', cache:'no-store', redirect:'error', headers:{ Accept:'text/csv' } }); }
        catch { throw new AdminApiError(0, 'network-error'); }
        if (!response.ok) {
            let code='request-failed';
            try { const problem=await response.json(); if(typeof problem.title==='string' && /^[a-z-]{1,80}$/.test(problem.title))code=problem.title; } catch { /* Sem detalhes do servidor. */ }
            throw new AdminApiError(response.status,code);
        }
        if (!(response.headers.get('Content-Type')??'').startsWith('text/csv')) throw new AdminApiError(0);
        const url=URL.createObjectURL(await response.blob());
        const link=document.createElement('a');link.href=url;link.download=fileName;document.body.append(link);link.click();link.remove();
        setTimeout(()=>URL.revokeObjectURL(url),1000);
    }
    async request(path, method = "GET", body, operation = false) {
        if (!path.startsWith("/") || path.includes("..")) throw new TypeError("Invalid administrative path.");
        if (method !== "GET" && !this.token) await this.antiforgery();
        const serialized = body === undefined ? undefined : JSON.stringify(body);
        const fingerprint = `${method}:${path}:${serialized ?? ""}`;
        const headers = { Accept: "application/json" };
        if (method !== "GET") { headers["Content-Type"] = "application/json"; headers.RequestVerificationToken = this.token; }
        if (operation) {
            if (!this.pending.has(fingerprint)) this.pending.set(fingerprint, this.uuid());
            headers["Idempotency-Key"] = this.pending.get(fingerprint);
        }
        let response;
        try { response = await this.fetcher(`/api/admin${path}`, { method, headers, body: serialized, credentials: "same-origin", cache: "no-store", redirect: "error" }); }
        catch { throw new AdminApiError(0, "network-error"); }
        if (!response.ok) {
            let code = "request-failed";
            try { const problem = await response.json(); if (typeof problem.title === "string" && /^[a-z-]{1,80}$/.test(problem.title)) code = problem.title; } catch { /* Sem detalhes internos. */ }
            if (response.status === 401) this.token = null;
            // 5xx pode ocorrer depois do commit; conservar a chave para repetição segura.
            if (operation && response.status < 500 && response.status !== 429) this.pending.delete(fingerprint);
            throw new AdminApiError(response.status, code);
        }
        if (response.status === 204) {
            if (operation) this.pending.delete(fingerprint);
            return null;
        }
        let result;
        try { result = await response.json(); } catch { throw new AdminApiError(0, "network-error"); }
        if (operation) this.pending.delete(fingerprint);
        return result;
    }
}

export const permission = { read: 1, support: 8, operate: 16, audit: 32 };
export function hasPermission(session, flag) { return !!session && (session.permissions & flag) === flag; }
export function requiresLogin(error) { return error.status === 401 && error.code !== "invalid-admin-credentials"; }
// Indicação visual apenas; o backend volta a validar a sessão e a janela MFA.
export function hasRecentMfa(session, now = Date.now()) {
    const mfa = Date.parse(session?.mfaUtc);
    return Number.isFinite(mfa) && now >= mfa && now - mfa < 5 * 60_000;
}
