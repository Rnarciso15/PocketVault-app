// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { getDomain } from "tldts";
import { normalizeServiceHost } from "../../../../branding/services/service-icon.js";

const LOCAL_HOSTS = new Set(["localhost", "127.0.0.1", "[::1]"]);

// Origem segura para o pedido de guardar: HTTPS sem credenciais no URL, ou HTTP apenas em
// localhost para ensaios. O URL vem sempre do browser (sender do frame de topo), nunca da página.
export function savePromptSite(value) {
    if (typeof value !== "string" || value.length < 1 || value.length > 4096) return null;
    let url;
    try { url = new URL(value); } catch { return null; }
    if (url.username || url.password || !url.hostname) return null;
    const hostname = url.hostname.toLowerCase().replace(/\.+$/, "");
    const local = LOCAL_HOSTS.has(hostname);
    if (url.protocol !== "https:" && !(url.protocol === "http:" && local)) return null;
    // A chave da lista «Nunca» e o ícone partilham a normalização do catálogo de serviços.
    const key = local ? hostname : normalizeServiceHost(url.href);
    if (!key) return null;
    const site = local ? hostname : (getDomain(hostname, { allowPrivateDomains: true }) ?? hostname);
    return Object.freeze({ origin: url.origin, host: hostname, key, site, pageUrl: url.href, https: url.protocol === "https:" });
}

export function isValidSiteKey(value) {
    if (typeof value !== "string" || value.length < 1 || value.length > 253) return false;
    if (LOCAL_HOSTS.has(value)) return true;
    return /^[a-z0-9.-]+$/.test(value) && normalizeServiceHost(value) === value;
}
