// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Estado «a decorrer» único para qualquer botão que dispara uma ação assíncrona: spinner (CSS puro, `.pv-spinner`) à frente de uma
// frase curta de progresso («A guardar…»), botão desativado e aria-busy. Sem estilos em linha (CSP): só atributos e classes.
// O conteúdo original (ícone, texto) é guardado e reposto exatamente como estava.
const idle = new WeakMap();

/// Liga ou desliga o estado ocupado. `label` já vem traduzido (t("A guardar…")). Idempotente.
export function setButtonBusy(button, on, label = "") {
    if (!button) return;
    if (on) {
        const doc = button.ownerDocument;
        if (!idle.has(button) && doc?.createElement && button.childNodes) {
            idle.set(button, [...button.childNodes]);
            const spinner = doc.createElement("span");
            spinner.className = "pv-spinner pv-spinner--inline";
            spinner.setAttribute("aria-hidden", "true");
            const text = doc.createElement("span");
            text.textContent = label;
            button.replaceChildren(spinner, text);
        } else if (label && idle.has(button)) {
            const text = button.childNodes[1];
            if (text) text.textContent = label;
        }
        if (button.dataset) button.dataset.busy = "";
        button.setAttribute?.("aria-busy", "true");
        button.disabled = true;
        return;
    }
    const original = idle.get(button);
    if (original) { idle.delete(button); button.replaceChildren(...original); }
    if (button.dataset) delete button.dataset.busy;
    button.removeAttribute?.("aria-busy");
    button.disabled = false;
}

/// Corre `action` com o botão ocupado e repõe-no no fim, mesmo com erro. Um segundo clique enquanto decorre é ignorado.
export async function withBusyButton(button, label, action) {
    if (!button || button.dataset?.busy !== undefined) return undefined;
    setButtonBusy(button, true, label);
    try { return await action(); }
    finally { setButtonBusy(button, false); }
}
