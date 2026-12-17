// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { CONFIGURED_SERVER_ORIGIN, PUBLIC_CLIENT_ID } from "./deployment-config.js";

export { CONFIGURED_SERVER_ORIGIN, PUBLIC_CLIENT_ID };

export function normalizeServerOrigin(value) {
    if (typeof value !== "string" || value.length === 0) throw new TypeError("INVALID_SERVER_ORIGIN");
    let parsed;
    try { parsed = new URL(value); } catch { throw new TypeError("INVALID_SERVER_ORIGIN"); }
    if (parsed.protocol !== "https:" || parsed.username || parsed.password || parsed.pathname !== "/" || parsed.search || parsed.hash || parsed.origin !== value || parsed.hostname.includes("*") || parsed.hostname.endsWith(".")) {
        throw new TypeError("INVALID_SERVER_ORIGIN");
    }
    return parsed.origin;
}

export function exactOriginPattern(origin) {
    const normalized = normalizeServerOrigin(origin);
    const parsed = new URL(normalized);
    const exactPort = parsed.port || (parsed.protocol === "https:" ? "443" : "");
    return `${parsed.protocol}//${parsed.hostname}:${exactPort}/*`;
}

export function endpoint(origin, path) {
    const normalized = normalizeServerOrigin(origin);
    if (typeof path !== "string") throw new TypeError("INVALID_ENDPOINT");
    const queryIndex = path.indexOf("?");
    const pathname = queryIndex < 0 ? path : path.slice(0, queryIndex);
    const query = queryIndex < 0 ? null : path.slice(queryIndex + 1);
    if (!/^\/(?:connect|api)\/[A-Za-z0-9_./{}-]+$/.test(pathname) || pathname.includes("..")) throw new TypeError("INVALID_ENDPOINT");
    if (query !== null) {
        const entryPath = /^\/api\/vaults\/[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}\/entries$/i;
        const canonicalCursor = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;
        const match = /^after=([0-9a-f-]+)$/.exec(query);
        if (!entryPath.test(pathname) || !match || !canonicalCursor.test(match[1])) throw new TypeError("INVALID_ENDPOINT");
    }
    return `${normalized}${path}`;
}
