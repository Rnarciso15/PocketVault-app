// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { catalog } from "../../design-system/generated/service-brands.js";

export function normalizeServiceHost(value) {
    if (typeof value !== "string" || !value.trim()) return null;
    try {
        const text = value.trim();
        if (/[\u0000-\u001f\u007f]/.test(text)) return null;
        const url = new URL(text.includes("://") ? text : `https://${text}`);
        if (!["http:", "https:"].includes(url.protocol) || url.username || url.password) return null;
        const host = url.hostname.toLowerCase().replace(/\.+$/, "").replace(/^www\./, "");
        return host.includes(".") ? host : null;
    } catch { return null; }
}

export function resolveServiceIcon(name, website) {
    const host = normalizeServiceHost(website);
    const source = (typeof name === "string" && name.trim()) || host || "";
    const initial = Array.from(source).find(c => /[\p{L}\p{N}]/u.test(c))?.toUpperCase() ?? "?";
    let match = -1;
    for (let index = 0; index < catalog.brands.length; index++) {
        const brand = catalog.brands[index];
        if (host && (host === brand.host || host.endsWith(`.${brand.host}`))
            && (match < 0 || brand.host.length > catalog.brands[match].host.length)) match = index;
    }
    if (match >= 0) {
        const brand = catalog.brands[match];
        const image = host === brand.host || brand.subdomains?.includes(host) ? brand.image : null;
        return { initial, className: `pv-service-${match}`, image };
    }
    const seed = host ?? source.trim().toLowerCase();
    let hash = 2166136261;
    for (let index = 0; index < seed.length; index++) hash = Math.imul(hash ^ seed.charCodeAt(index), 16777619) >>> 0;
    return { initial, className: `pv-service-fallback-${hash % catalog.monogramPalette.length}`, image: null };
}

// Só cria recursos locais conhecidos: nenhum URL da entrada é usado como src.
export function renderServiceIcon(element, document, name, website, { large = false, assetBase = "/images/services/" } = {}) {
    const icon = resolveServiceIcon(name, website);
    element.className = `pv-avatar pv-service-avatar ${large ? "pv-avatar--lg " : ""}${icon.className}`;
    element.setAttribute("aria-hidden", "true");
    element.replaceChildren();
    if (icon.image) {
        const image = document.createElement("img");
        image.src = assetBase + "icons.svg#" + icon.image.slice(0, -4);
        image.alt = "";
        image.addEventListener("error", () => {
            if (image.parentNode !== element || element.isConnected === false) return;
            element.replaceChildren();
            element.textContent = icon.initial;
        }, { once: true });
        element.append(image);
    } else element.textContent = icon.initial;
}
