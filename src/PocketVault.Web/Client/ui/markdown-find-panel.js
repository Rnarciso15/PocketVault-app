// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Painel de procurar e substituir do editor de notas (Ctrl+F / Ctrl+H, F3 / Shift+F3, Esc).
//
// O painel não conhece o DOM do editor: fala com um «anfitrião» { getState, apply, select, focusEditor, highlight,
// clearHighlight }. `apply` é um único commit (um passo de desfazer); `select` muda a seleção do modelo sem roubar o
// foco ao painel. A contagem («3 de 12») vai para um elemento role=status/aria-live. Tudo por textContent/atributos.
import { t, tf } from "../i18n/i18n.js";
import { MAX_MATCHES, findMatches, replaceAll, replaceOne } from "./markdown-search.js";

const plural = (count, one, many) => `${count} ${count === 1 ? one : many}`;

export function createFindPanel({
    doc, panel, searchInput, replaceInput, replaceRow, caseBox = null, wordBox = null, countElement,
    previousButton = null, nextButton = null, replaceButton = null, replaceAllButton = null, closeButton = null,
    host, announce = () => {}, debounceMs = 120
}) {
    let open = false;
    let matches = [];
    let index = -1;
    let origin = 0;
    let timer = null;

    const options = () => ({ caseSensitive: Boolean(caseBox?.checked), wholeWord: Boolean(wordBox?.checked) });

    function showCount() {
        const query = searchInput.value;
        if (!query) countElement.textContent = "";
        else if (matches.length === 0) countElement.textContent = "Sem resultados";
        else countElement.textContent = `${index + 1} de ${matches.length}${matches.length >= MAX_MATCHES ? "+" : ""}`;
    }

    function selectCurrent() {
        const match = matches[index];
        if (match) host.select(match.start, match.end);
        host.highlight(matches, index);
        showCount();
    }

    /// Volta a procurar e escolhe a primeira ocorrência a partir de `anchor`.
    function search(anchor) {
        if (timer !== null) { clearTimeout(timer); timer = null; }
        const value = host.getState().value;
        matches = findMatches(value, searchInput.value, options());
        if (matches.length === 0) { index = -1; host.clearHighlight(); showCount(); return; }
        index = matches.findIndex(match => match.start >= anchor);
        if (index < 0) index = 0;
        selectCurrent();
    }

    function schedule(anchor) {
        if (timer !== null) clearTimeout(timer);
        // Em notas grandes a procura (O(tamanho da nota)) só corre depois de uma pausa na escrita.
        if (debounceMs <= 0 || host.getState().value.length < 50000) { search(anchor); return; }
        timer = setTimeout(() => search(anchor), debounceMs);
    }

    const anchorOfCurrent = () => matches[index]?.start ?? origin;

    function step(backward) {
        if (!open) return false;
        if (matches.length === 0) { search(origin); if (matches.length === 0) return false; }
        index = (index + (backward ? -1 : 1) + matches.length) % matches.length;
        selectCurrent();
        return true;
    }

    function replaceCurrent() {
        const match = matches[index];
        if (!match) return;
        const state = host.getState();
        const next = replaceOne(state.value, match, replaceInput.value);
        if (!next) { announce(t("Esta ocorrência atravessa formatação: altere-a diretamente no texto.")); return; }
        host.apply(next);
        search(next.selectionEnd);
    }

    function replaceEverything() {
        if (matches.length === 0) return;
        const result = replaceAll(host.getState().value, matches, replaceInput.value);
        if (result.replaced === 0) { announce("Nenhuma ocorrência pôde ser substituída: todas atravessam formatação."); return; }
        host.apply({ value: result.value, selectionStart: result.selectionStart, selectionEnd: result.selectionEnd });
        let message = plural(result.replaced, "substituição", "substituições");
        if (result.skipped > 0) message += `; ${result.skipped} ${result.skipped === 1 ? "ocorrência atravessa formatação e não foi substituída" : "ocorrências atravessam formatação e não foram substituídas"}`;
        announce(`${message}.`);
        search(result.selectionStart);
    }

    function show(withReplace) {
        const state = host.getState();
        const selected = state.value.slice(state.selectionStart, state.selectionEnd);
        if (!open) origin = state.selectionStart;
        if (selected && !selected.includes("\n") && selected.length <= 200) searchInput.value = selected;
        open = true;
        panel.hidden = false;
        if (withReplace) replaceRow.hidden = false;
        else if (!replaceRow.hidden && !withReplace) replaceRow.hidden = true;
        searchInput.focus?.();
        searchInput.select?.();
        search(origin);
    }

    /// Fecha o painel; `restoreFocus` false ao trocar de nota ou bloquear (o foco não volta a um editor a fechar).
    function close(restoreFocus = true) {
        if (!open) return;
        open = false;
        if (timer !== null) { clearTimeout(timer); timer = null; }
        panel.hidden = true;
        host.clearHighlight();
        matches = [];
        index = -1;
        if (restoreFocus) host.focusEditor();
    }

    function onKeyDown(event) {
        if (event.pvFindHandled) return;
        event.pvFindHandled = true;
        const modifier = event.ctrlKey || event.metaKey;
        if (event.key === "Escape") { event.preventDefault(); event.stopPropagation?.(); close(); return; }
        if (event.key === "F3") { event.preventDefault(); step(event.shiftKey); return; }
        if (modifier && !event.altKey && String(event.key).toLowerCase() === "f") { event.preventDefault(); show(!replaceRow.hidden); return; }
        if (modifier && !event.altKey && String(event.key).toLowerCase() === "h") { event.preventDefault(); show(true); return; }
        if (event.key === "Enter" && !modifier) {
            event.preventDefault();
            if (event.target === replaceInput && !event.shiftKey) replaceCurrent();
            else step(event.shiftKey);
        }
    }

    searchInput.addEventListener("input", () => schedule(origin));
    searchInput.addEventListener("keydown", onKeyDown);
    replaceInput.addEventListener("keydown", onKeyDown);
    panel.addEventListener("keydown", onKeyDown);
    for (const box of [caseBox, wordBox]) box?.addEventListener("change", () => search(anchorOfCurrent()));
    previousButton?.addEventListener("click", () => step(true));
    nextButton?.addEventListener("click", () => step(false));
    replaceButton?.addEventListener("click", replaceCurrent);
    replaceAllButton?.addEventListener("click", replaceEverything);
    closeButton?.addEventListener("click", () => close());

    return {
        open: show,
        close,
        next: () => step(false),
        previous: () => step(true),
        isOpen: () => open,
        /// A nota mudou (escrita, desfazer…): refaz a contagem se o painel estiver aberto.
        refresh() { if (open) schedule(anchorOfCurrent()); }
    };
}
