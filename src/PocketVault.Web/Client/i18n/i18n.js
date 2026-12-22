// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Idioma da interface da Web (PT/EN). A escolha é uma preferência do browser (localStorage), nunca um dado do cofre.
// O texto de origem é o português: t() devolve-o tal e qual quando o idioma é PT ou não há tradução.
import { EN } from "./en.js";

export const LANGUAGES = Object.freeze(["pt-PT", "en"]);
const KEY = "pv-lang";

export function normalizeLanguage(value) {
    const v = String(value ?? "").toLowerCase();
    return v.startsWith("en") ? "en" : v.startsWith("pt") ? "pt-PT" : null;
}

export function storedLanguage(storage = safeStorage()) {
    try { return normalizeLanguage(storage?.getItem(KEY)); } catch { return null; }
}

export function detectLanguage(nav = globalThis.navigator, storage = safeStorage()) {
    return storedLanguage(storage) ?? normalizeLanguage(nav?.language) ?? "pt-PT";
}

function safeStorage() { try { return globalThis.localStorage; } catch { return null; } }

// O idioma fica definido ao carregar o módulo (só num browser): as constantes de texto dos outros módulos já nascem no
// idioma certo. Mudar de idioma faz-se guardando a escolha e recarregando a página.
let current = "pt-PT";
export const currentLanguage = () => current;
export const isEnglish = () => current === "en";

export function setLanguage(language, { persist = true, doc = globalThis.document } = {}) {
    current = normalizeLanguage(language) ?? "pt-PT";
    if (persist) { try { safeStorage()?.setItem(KEY, current); } catch { /* sem armazenamento: vale só nesta página */ } }
    if (doc?.documentElement) doc.documentElement.lang = current;
    return current;
}

export const t = pt => (current === "en" && EN[pt]) || pt;
/// Mensagens com valores: "{n} itens" → t() e depois substitui {n}. Os valores nunca passam pelo dicionário.
export const tf = (pt, values = {}) => t(pt).replace(/\{(\w+)\}/g, (m, k) => (k in values ? String(values[k]) : m));

const ATTRIBUTES = ["aria-label", "title", "placeholder", "alt", "data-password-label"];

/// Traduz o markup estático (texto e atributos) de um ramo. Guarda o original em português para poder voltar atrás.
export function translateStatic(root, doc = root.ownerDocument ?? globalThis.document) {
    const walker = doc.createTreeWalker(root, 4 /* NodeFilter.SHOW_TEXT */);
    const nodes = [];
    for (let n = walker.nextNode(); n; n = walker.nextNode()) nodes.push(n);
    for (const node of nodes) {
        const parent = node.parentElement;
        if (!parent || /^(SCRIPT|STYLE|TEXTAREA)$/.test(parent.tagName)) continue;
        const source = node.__pvSource ?? node.nodeValue;
        const trimmed = source.replace(/\s+/g, " ").trim();
        if (!trimmed) continue;
        const target = t(trimmed);
        if (node.__pvSource === undefined && target === trimmed) continue;
        node.__pvSource = source;
        node.nodeValue = target === trimmed ? source : source.replace(source.trim(), target);
    }
    for (const el of root.querySelectorAll("*")) {
        for (const name of ATTRIBUTES) {
            if (!el.hasAttribute(name)) continue;
            el.__pvAttr ??= {};
            const source = el.__pvAttr[name] ?? el.getAttribute(name);
            const target = t(source.trim());
            if (el.__pvAttr[name] === undefined && target === source.trim()) continue;
            el.__pvAttr[name] = source;
            el.setAttribute(name, target === source.trim() ? source : target);
        }
    }
}

if (globalThis.document) setLanguage(detectLanguage(), { persist: false });
