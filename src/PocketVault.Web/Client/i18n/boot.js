// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Arranque do idioma em qualquer página: aplica a preferência do browser ao markup e volta a aplicá-la quando o Blazor
// troca o conteúdo numa navegação melhorada. Só texto de interface; nunca dados do utilizador.
import { detectLanguage, setLanguage, translateStatic } from "./i18n.js";

let started = false;
export function bootLanguage(doc = document) {
    if (started) return;
    started = true;
    const apply = () => { setLanguage(detectLanguage(), { persist: false }); translateStatic(doc.body); };
    apply();
    globalThis.Blazor?.addEventListener?.("enhancedload", apply);
    doc.addEventListener("pv-language-changed", () => translateStatic(doc.body));
}

/// Botões [data-account-lang]: escolher um idioma guarda-o e recarrega a página. O indicador do seletor desliza (CSS,
/// com overshoot) para a opção escolhida antes de recarregar; com movimento reduzido recarrega logo.
const SETTLE_MS = 440;
export function bindLanguageButtons(root, attribute, doc = document) {
    const buttons = [...root.querySelectorAll("[" + attribute + "]")];
    const mark = (now = detectLanguage()) => { for (const b of buttons) b.setAttribute("aria-pressed", String(b.getAttribute(attribute) === now)); };
    const reduced = () => !!doc.defaultView?.matchMedia?.("(prefers-reduced-motion: reduce)").matches;
    let leaving = false;
    for (const b of buttons) b.addEventListener("click", () => {
        if (leaving) return;
        const language = b.getAttribute(attribute);
        if (language === detectLanguage()) return;
        leaving = true;
        setLanguage(language, { persist: true });
        mark(language);
        const reload = () => doc.defaultView.location.reload();
        if (reduced()) reload(); else doc.defaultView.setTimeout(reload, SETTLE_MS);
    });
    mark();
}

/// Seletor de idioma com ligações (páginas sem sessão, p. ex. «Recuperar a conta»): guarda a escolha, o indicador desliza
/// e só depois a página navega; com movimento reduzido navega logo.
export function bindLanguageLinks(root, doc = document) {
    for (const link of root.querySelectorAll("[data-lang-link]")) {
        const group = link.parentElement;
        const current = group.querySelector(":scope > [aria-current='page']");
        link.addEventListener("click", event => {
            if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            setLanguage(link.getAttribute("data-lang-link"), { persist: true });
            link.setAttribute("aria-current", "page");
            current?.removeAttribute("aria-current");
            const go = () => doc.defaultView.location.assign(link.href);
            if (doc.defaultView?.matchMedia?.("(prefers-reduced-motion: reduce)").matches) go(); else doc.defaultView.setTimeout(go, SETTLE_MS);
        });
    }
}
