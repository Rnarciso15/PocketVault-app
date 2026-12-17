// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Skeleton de carregamento: blocos com a forma do conteúdo final (linhas de lista com avatar e duas linhas, cartões,
// títulos). Só aparece se o carregamento passar de SKELETON_DELAY_MS (evita o pisco em respostas rápidas); o contentor
// leva aria-busy e um texto «A carregar» para leitores de ecrã. Estilo em css/base.css (.pv-skeleton), sem inline.
export const SKELETON_DELAY_MS = 150;

function block(doc, ...modifiers) {
    const span = doc.createElement("span");
    span.className = ["pv-skeleton__block", ...modifiers.map(name => `pv-skeleton__block--${name}`)].join(" ");
    span.setAttribute("aria-hidden", "true");
    return span;
}

/// A forma do conteúdo: "list" (linhas com avatar + duas linhas), "cards", "detail" (título + linhas).
export function createSkeleton(doc, shape = "list", rows = 5) {
    const root = doc.createElement("div");
    root.className = "pv-skeleton";
    root.setAttribute("data-pv-skeleton", shape);
    if (shape === "list") {
        for (let index = 0; index < rows; index += 1) {
            const row = doc.createElement("div");
            row.className = "pv-skeleton__row";
            const text = doc.createElement("span");
            text.append(block(doc, "line"), block(doc, "line", "short"));
            row.append(block(doc, "avatar"), text);
            root.append(row);
        }
    } else if (shape === "cards") {
        for (let index = 0; index < rows; index += 1) root.append(block(doc, "card"));
    } else {
        root.append(block(doc, "title"));
        for (let index = 0; index < rows; index += 1) root.append(block(doc, "line", index % 2 ? "short" : ""));
    }
    const status = doc.createElement("span");
    status.className = "pv-sr-only";
    status.setAttribute("role", "status");
    status.textContent = "A carregar";
    root.append(status);
    return root;
}

/// Mostra o skeleton em `container` se `done` demorar mais de `delayMs`; devolve a promessa de `done` e retira-o no fim
/// (quem chama pinta depois o conteúdo real). `schedule`/`cancel` são injetáveis para teste.
export async function withSkeleton(container, done, { shape = "list", rows = 5, delayMs = SKELETON_DELAY_MS,
    schedule = setTimeout, cancel = clearTimeout } = {}) {
    const doc = container.ownerDocument;
    let shown = null;
    const timer = schedule(() => {
        shown = createSkeleton(doc, shape, rows);
        container.setAttribute("aria-busy", "true");
        container.replaceChildren(shown);
    }, delayMs);
    try {
        return await (typeof done === "function" ? done() : done);
    } finally {
        cancel(timer);
        container.removeAttribute("aria-busy");
        if (shown && container.contains(shown)) shown.remove();
    }
}
