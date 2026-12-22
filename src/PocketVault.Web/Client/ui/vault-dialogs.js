// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// O bloqueio cancela o diálogo e remove também o texto desencriptado que continha.
import { t, tf } from "../i18n/i18n.js";
const STILL = Object.freeze({ dialog() {}, leave(_element, done) { done?.(); } });

export function createVaultDialogs(doc, motion = STILL) {
    let cancelActive = null;
    // Diálogos já decididos que ainda estão a sair: o bloqueio limpa-os sem esperar pela animação.
    const leaving = new Set();

    function show(message, value, heading = t("Confirmar eliminação"), accept = "Apagar") {
        cancelActive?.(true, false);
        return new Promise(resolve => {
            const previous = doc.activeElement;
            const dialog = doc.createElement("dialog");
            dialog.className = "pv-vault-dialog";
            // A entrada e a saída deste diálogo são feitas em JavaScript (motion.js): o CSS de diálogos nativos não lhe toca.
            dialog.setAttribute("data-vault-motion", "script");
            dialog.setAttribute("aria-labelledby", "pv-vault-dialog-title");
            dialog.setAttribute("aria-describedby", "pv-vault-dialog-message");
            const form = doc.createElement("form");
            const title = doc.createElement("h2");
            title.id = "pv-vault-dialog-title";
            title.textContent = value === undefined ? heading : "Mudar nome da pasta";
            const description = doc.createElement("p");
            description.id = "pv-vault-dialog-message";
            description.textContent = message;
            const input = doc.createElement("input");
            input.type = "text";
            input.id = "pv-vault-dialog-name";
            input.value = value ?? "";
            input.required = true;
            const label = doc.createElement("label");
            label.htmlFor = input.id;
            label.textContent = t("Nome da pasta");
            const actions = doc.createElement("div");
            actions.className = "pv-vault-dialog__actions";
            const cancel = doc.createElement("button");
            cancel.type = "button";
            cancel.className = "pv-button";
            cancel.textContent = "Cancelar";
            const submit = doc.createElement("button");
            submit.type = "submit";
            submit.className = "pv-button pv-button--primary";
            submit.textContent = value === undefined ? accept : "Guardar nome";
            actions.append(cancel, submit);
            form.append(title, description);
            if (value !== undefined) form.append(label, input);
            form.append(actions);
            dialog.append(form);
            let removed = false;
            const teardown = restoreFocus => {
                if (removed) return;
                removed = true;
                leaving.delete(clearNow);
                dialog.close();
                input.value = "";
                description.textContent = "";
                dialog.replaceChildren();
                dialog.remove();
                if (restoreFocus && previous?.isConnected) previous.focus();
            };
            const clearNow = () => teardown(false);
            // A resposta segue já; só o fecho e a limpeza esperam pela saída (120 ms), exceto num bloqueio.
            const finish = (result, restoreFocus = true, animate = false) => {
                if (cancelActive !== dismiss) return;
                cancelActive = null;
                if (animate) leaving.add(clearNow);
                if (animate) motion.leave(dialog, () => teardown(restoreFocus));
                else teardown(restoreFocus);
                resolve(result);
            };
            const dismiss = (restoreFocus = true, animate = false) => finish(value === undefined ? false : null, restoreFocus, animate);
            cancelActive = dismiss;
            dialog.addEventListener("keydown", event => event.stopPropagation());
            cancel.addEventListener("click", () => dismiss(true, true));
            dialog.addEventListener("cancel", event => { event.preventDefault(); dismiss(true, true); });
            form.addEventListener("submit", event => {
                event.preventDefault();
                if (value !== undefined && !input.value.trim()) { input.focus(); return; }
                finish(value === undefined ? true : input.value.trim(), true, true);
            });
            doc.body.append(dialog);
            dialog.showModal();
            motion.dialog(dialog);
            if (value === undefined) cancel.focus();
            else { input.focus(); input.select(); }
        });
    }

    return {
        confirm: (message, heading, accept) => show(message, undefined, heading, accept),
        prompt: (message, value) => show(message, value),
        cancel: () => {
            cancelActive?.(false);
            for (const clear of [...leaving]) clear();
        }
    };
}
