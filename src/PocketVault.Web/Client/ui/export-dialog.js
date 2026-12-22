// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Diálogo de exportação: aviso de ficheiro sem cifra, formato e repetição da password principal.
// A password só existe no campo e na chamada de `verify`; é apagada ao fechar. O bloqueio do cofre fecha o diálogo.
import { setButtonBusy } from "./busy-button.js";
import { t, tf } from "../i18n/i18n.js";

const FORMATS = Object.freeze([
    ["google", t("Google / genérico"), "name, url, username, password, note"],
    ["bitwarden", "Bitwarden", "com pastas"],
    ["keepass", "KeePassXC", "com grupos"]
]);

export function createExportDialog(doc) {
    let cancelActive = null;

    /// `verify(password)` devolve true se a password principal estiver certa. Resolve `{ format }` ou `null` se cancelado.
    function ask(verify) {
        cancelActive?.();
        return new Promise(resolve => {
            const previous = doc.activeElement;
            const dialog = doc.createElement("dialog");
            dialog.className = "pv-vault-dialog";
            dialog.setAttribute("aria-labelledby", "pv-export-title");
            dialog.setAttribute("aria-describedby", "pv-export-warning");
            const form = doc.createElement("form");
            const title = doc.createElement("h2");
            title.id = "pv-export-title";
            title.textContent = t("Exportar as passwords");
            const warning = doc.createElement("p");
            warning.id = "pv-export-warning";
            warning.textContent = t("O ficheiro CSV não é cifrado: quem o abrir lê as tuas passwords. Guarda-o num sítio de confiança e apaga-o depois de importar.");
            const group = doc.createElement("fieldset");
            const legend = doc.createElement("legend");
            legend.textContent = "Formato";
            group.append(legend);
            const radios = FORMATS.map(([value, name, detail], index) => {
                const label = doc.createElement("label");
                const radio = doc.createElement("input");
                radio.type = "radio";
                radio.name = "pv-export-format";
                radio.value = value;
                radio.checked = index === 0;
                label.append(radio, ` ${name} (${detail})`);
                group.append(label);
                return radio;
            });
            const passwordLabel = doc.createElement("label");
            passwordLabel.htmlFor = "pv-export-password";
            passwordLabel.textContent = "Password principal";
            const password = doc.createElement("input");
            password.type = "password";
            password.id = "pv-export-password";
            password.autocomplete = "current-password";
            password.required = true;
            password.maxLength = 256;
            const error = doc.createElement("p");
            error.setAttribute("role", "alert");
            error.hidden = true;
            const actions = doc.createElement("div");
            actions.className = "pv-vault-dialog__actions";
            const cancel = doc.createElement("button");
            cancel.type = "button";
            cancel.className = "pv-button";
            cancel.textContent = "Cancelar";
            const submit = doc.createElement("button");
            submit.type = "submit";
            submit.className = "pv-button pv-button--primary";
            submit.textContent = "Exportar";
            actions.append(cancel, submit);
            form.append(title, warning, group, passwordLabel, password, error, actions);
            dialog.append(form);
            let finished = false;
            const finish = (result, restoreFocus = true) => {
                if (finished) return;
                finished = true;
                cancelActive = null;
                password.value = "";
                dialog.close();
                dialog.replaceChildren();
                dialog.remove();
                if (restoreFocus && previous?.isConnected) previous.focus();
                resolve(result);
            };
            const dismiss = (restoreFocus = true) => finish(null, restoreFocus);
            cancelActive = () => dismiss(false);
            dialog.addEventListener("keydown", event => event.stopPropagation());
            cancel.addEventListener("click", () => dismiss());
            dialog.addEventListener("cancel", event => { event.preventDefault(); dismiss(); });
            form.addEventListener("submit", async event => {
                event.preventDefault();
                if (!password.value) { password.focus(); return; }
                const typed = password.value;
                password.value = "";
                setButtonBusy(submit, true, t("A confirmar…"));
                let ok = false;
                try { ok = (await verify(typed)) === true; } catch { ok = false; }
                if (finished) return;
                setButtonBusy(submit, false);
                if (!ok) {
                    error.textContent = t("Password principal incorreta. Nada foi exportado.");
                    error.hidden = false;
                    password.focus();
                    return;
                }
                finish({ format: radios.find(radio => radio.checked)?.value ?? "google" });
            });
            doc.body.append(dialog);
            dialog.showModal();
            password.focus();
        });
    }

    return { ask, cancel: () => cancelActive?.() };
}
