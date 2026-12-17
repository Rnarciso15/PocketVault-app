// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Textos visíveis da extensão: i18n nativo do browser (`chrome.i18n`, pastas `_locales/`). O idioma segue o
// do browser; sem dados enviados, sem permissões novas e sem código remoto. A língua por omissão é pt_PT.
// A chave que falta devolve a própria chave (visível nos testes, nunca texto inventado).
export function t(key, ...substitutions) {
    const i18n = globalThis.chrome?.i18n;
    if (typeof i18n?.getMessage !== "function") return key;
    const text = i18n.getMessage(key, substitutions.map(String));
    return typeof text === "string" && text !== "" ? text : key;
}

// Etiqueta BCP 47 do idioma realmente usado pelas mensagens (pt-PT ou en-GB), não a do browser:
// um browser pt-BR recebe os textos pt-PT por omissão, por isso o `lang` do documento diz pt-PT.
export function documentLanguage() {
    return t("documentLang");
}

// Preenche `data-i18n` (texto), `data-i18n-aria-label` e `data-i18n-title` e acerta o `lang`.
// Só usa textContent e setAttribute: nunca HTML.
export function localizeDocument(doc = globalThis.document) {
    if (!doc || typeof doc.querySelectorAll !== "function") return;
    if (doc.documentElement) doc.documentElement.lang = documentLanguage();
    for (const element of doc.querySelectorAll("[data-i18n]")) element.textContent = t(element.getAttribute("data-i18n"));
    for (const element of doc.querySelectorAll("[data-i18n-aria-label]")) element.setAttribute("aria-label", t(element.getAttribute("data-i18n-aria-label")));
    for (const element of doc.querySelectorAll("[data-i18n-placeholder]")) element.setAttribute("placeholder", t(element.getAttribute("data-i18n-placeholder")));
    for (const element of doc.querySelectorAll("[data-i18n-title]")) element.setAttribute("title", t(element.getAttribute("data-i18n-title")));
}
