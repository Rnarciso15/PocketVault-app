// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Evento que o cofre emite na raiz ao bloquear: qualquer password revelada volta a ficar oculta (ADR de segurança da conta).
import { t } from "../i18n/i18n.js";
export const LOCK_EVENT = "pocketvault:lock";

// A revelação é transitória e nunca copia ou guarda o valor do campo.
export function bindPasswordVisibility(root) {
    const doc = root.ownerDocument;
    const cleanups = [];
    const masks = [];
    const listen = (target, name, handler, capture = false) => {
        target.addEventListener(name, handler, capture);
        cleanups.push(() => target.removeEventListener(name, handler, capture));
    };
    for (const button of root.querySelectorAll("[data-password-toggle]")) {
        const input = root.querySelector(`#${button.getAttribute("data-password-toggle")}`);
        const wrapper = button.closest(".pv-field-input");
        const label = button.getAttribute("data-password-label");
        // Nome constante e estado em aria-pressed: mudar os dois fazia o leitor de ecrã dizer «Esconder…, premido».
        const name = `${t("Mostrar")} ${label}`;
        button.setAttribute("aria-label", name);
        button.title = name;
        const set = showing => {
            input.type = showing ? "text" : "password";
            button.setAttribute("aria-pressed", String(showing));
            button.querySelector("[data-password-show]").hidden = showing;
            button.querySelector("[data-password-hide]").hidden = !showing;
        };
        const mask = () => set(false);
        masks.push(mask);
        mask();
        listen(button, "click", () => { if (!input.disabled) set(input.type === "password"); });
        listen(wrapper, "focusout", event => { if (!wrapper.contains(event.relatedTarget)) mask(); });
    }
    const maskAll = () => masks.forEach(mask => mask());
    listen(root, "submit", maskAll, true);
    listen(root, "reset", maskAll);
    listen(root, LOCK_EVENT, maskAll);
    listen(doc, "visibilitychange", () => { if (doc.visibilityState === "hidden") maskAll(); });
    return () => { maskAll(); cleanups.forEach(cleanup => cleanup()); };
}
