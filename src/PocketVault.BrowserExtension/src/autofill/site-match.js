// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { getDomain } from "tldts";

const BARE_HOST = /^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z][a-z0-9-]*[a-z0-9](?::\d{1,5})?(?:[/?#]\S*)?$/i;

function parseWithScheme(value, scheme) {
    try {
        const url = new URL(value);
        return url.protocol === `${scheme}:` && url.username === "" && url.password === "" && url.hostname ? url : null;
    } catch { return null; }
}
function parseHttps(value) { return parseWithScheme(value, "https"); }

// Endereço guardado numa entrada. Aceita https://…, http://… (só como origem de um upgrade para https) e um endereço sem
// esquema («example.com», «example.com/entrar»), lido como HTTPS nesse mesmo host. Tudo o resto (utilizador@host,
// «localhost», texto livre, outros esquemas) é recusado.
function parseCredentialUrl(value) {
    if (typeof value !== "string") return null;
    const text = value.trim();
    if (!text || text.length > 4096) return null;
    if (/^https:/i.test(text)) return parseHttps(text);
    if (/^http:/i.test(text)) return parseWithScheme(text, "http");
    return BARE_HOST.test(text) ? parseHttps(`https://${text}`) : null;
}

// «www.example.com» e «example.com» são o mesmo site, mas só quando o resto é um domínio registável (nunca para sufixos
// públicos como github.io ou co.uk, onde «www» é de outra pessoa).
function canonicalHost(hostname) {
    if (hostname.startsWith("www.")) {
        const rest = hostname.slice(4);
        if (getDomain(rest, { extractHostname: false, allowPrivateDomains: true }) === rest) return rest;
    }
    return hostname;
}

export function hostsEquivalent(first, second) {
    return typeof first === "string" && typeof second === "string" && canonicalHost(first) === canonicalHost(second);
}

// Anfitrião de uma entrada para apresentação, ou "" quando o endereço não é utilizável.
export function credentialHostOf(value) {
    return parseCredentialUrl(value)?.hostname ?? "";
}

// A credential may serve its own host and its subdomains, but never a sibling or a
// lookalike registrable domain. URL performs the origin parsing; tldts only applies PSL.
// A página tem de ser HTTPS; uma credencial guardada com http:// serve a mesma origem em https (upgrade), nunca o contrário.
export function credentialMatchesPage(credentialUrl, pageUrl, { allowSubdomains = false } = {}) {
    const credential = parseCredentialUrl(credentialUrl);
    const page = parseHttps(pageUrl);
    if (!credential || !page) return false;
    if (credential.port !== page.port) return false;
    const credentialHost = canonicalHost(credential.hostname);
    const pageHost = canonicalHost(page.hostname);
    if (pageHost === credentialHost) return true;
    if (!allowSubdomains) return false;
    const credentialDomain = getDomain(credentialHost, { extractHostname: false, allowPrivateDomains: true });
    const pageDomain = getDomain(pageHost, { extractHostname: false, allowPrivateDomains: true });
    if (!credentialDomain || credentialDomain !== pageDomain) return false;
    return pageHost.endsWith(`.${credentialHost}`);
}
