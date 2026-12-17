// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Simula `chrome.i18n` com os ficheiros reais de `_locales/` para os testes em Node. Importar como primeira
// linha do teste (efeito lateral). Qualquer `globalThis.chrome = {...}` atribuído depois recebe `i18n` por omissão.
import { readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const catalogues = new Map();

export function loadCatalogue(locale) {
    if (!catalogues.has(locale)) catalogues.set(locale, JSON.parse(readFileSync(path.join(root, "_locales", locale, "messages.json"), "utf8")));
    return catalogues.get(locale);
}

export function createI18n(locale = "pt_PT") {
    return {
        getMessage(key, substitutions = []) {
            const entry = loadCatalogue(locale)[key];
            if (!entry) return "";
            const list = Array.isArray(substitutions) ? substitutions : [substitutions];
            return entry.message.replace(/\$([A-Z0-9_]+)\$/g, (_, name) => {
                const placeholder = Object.entries(entry.placeholders ?? {}).find(([id]) => id.toUpperCase() === name);
                const index = Number(/^\$(\d)$/.exec(placeholder?.[1].content ?? "")?.[1]);
                return Number.isInteger(index) ? String(list[index - 1] ?? "") : "";
            });
        },
        getUILanguage: () => locale.replace("_", "-")
    };
}

let current = null;
let activeLocale = "pt_PT";

export function useLocale(locale) {
    activeLocale = locale;
    if (current) current = Object.assign(current, { i18n: createI18n(locale) });
}

function withI18n(value) {
    return value && typeof value === "object" && !value.i18n ? Object.assign(value, { i18n: createI18n(activeLocale) }) : value;
}

Object.defineProperty(globalThis, "chrome", {
    configurable: true,
    enumerable: true,
    get() { return current; },
    set(value) { current = withI18n(value); }
});
globalThis.chrome = { i18n: createI18n(activeLocale) };

const escapeAttribute = value => value.replaceAll("&", "&amp;").replaceAll('"', "&quot;");
const escapeText = value => value.replaceAll("&", "&amp;").replaceAll("<", "&lt;");

// Devolve o HTML como o browser o apresenta depois de `localizeDocument`: texto e atributos `aria-label`/`title`
// preenchidos a partir de `_locales/<locale>` e os atributos `data-i18n*` removidos. Só para asserções de estrutura.
export function localizeHtml(html, locale = "pt_PT") {
    const i18n = createI18n(locale);
    return html
        .replace(/(<([a-z0-9]+)\b[^>]*?)\sdata-i18n="([^"]+)"([^>]*>)<\/\2>/g, (_, open, tag, key, rest) => `${open}${rest}${escapeText(i18n.getMessage(key))}</${tag}>`)
        .replace(/\sdata-i18n-(aria-label|title|placeholder)="([^"]+)"/g, (_, attribute, key) => ` ${attribute}="${escapeAttribute(i18n.getMessage(key))}"`);
}
