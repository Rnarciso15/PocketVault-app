// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { setButtonBusy } from "../ui/busy-button.js";
import { createAccountSession } from "./account-session.js";

const tokenPattern = /^[A-Za-z0-9_-]{43}$/;

export function consumePasswordResetToken(location = window.location, history = window.history) {
    const fragment = location.hash.startsWith("#") ? location.hash.slice(1) : location.hash;
    const values = new URLSearchParams(fragment);
    const token = values.get("reset");
    history.replaceState(history.state, "", location.pathname);
    return values.size === 1 && tokenPattern.test(token ?? "") ? token : null;
}

export function initializeAccountPasswordRecovery(root, dependencies = {}) {
    const english = root.dataset.language === "en";
    const resetForm = root.querySelector("[data-password-reset-form]");
    const requestForm = root.querySelector("[data-password-reset-request-form]");
    const status = root.querySelector("[data-password-reset-status]");
    const account = dependencies.account ?? createAccountSession(dependencies);
    const token = consumePasswordResetToken();
    const message = (pt, en) => english ? en : pt;

    if (resetForm) {
        resetForm.hidden = !token;
        if (!token) status.textContent = message(
            "Esta ligação é inválida, expirou ou já foi utilizada. Pede uma nova ligação.",
            "This link is invalid, expired, or has already been used. Request a new one.");
        resetForm.addEventListener("submit", async event => {
            event.preventDefault();
            const password = root.querySelector("[data-password-reset-new]");
            const confirmation = root.querySelector("[data-password-reset-confirm]");
            if (!token || password.value !== confirmation.value) {
                status.textContent = message("Confirma a mesma password da conta nos dois campos.", "Enter the same account password in both fields.");
                return;
            }
            const button = resetForm.querySelector("[type=submit]");
            setButtonBusy(button, true, message("A guardar…", "Saving…"));
            try {
                const completed = await account.completePasswordReset(token, password.value, english ? "en" : "pt-PT");
                password.value = "";
                confirmation.value = "";
                resetForm.hidden = true;
                status.textContent = completed
                    ? message("Password da conta alterada. Entra e usa a tua password principal ou outro meio criptográfico legítimo para abrir o cofre.", "Account password changed. Sign in and use your master password or another legitimate cryptographic method to open the vault.")
                    : message("Esta ligação é inválida, expirou ou já foi utilizada. Pede uma nova ligação.", "This link is invalid, expired, or has already been used. Request a new one.");
            } catch {
                status.textContent = message("Não foi possível concluir o pedido. Tenta novamente mais tarde.", "The request could not be completed. Try again later.");
            } finally {
                setButtonBusy(button, false);
            }
        });
    }

    requestForm?.addEventListener("submit", async event => {
        event.preventDefault();
        const email = root.querySelector("[data-password-reset-email]").value;
        const button = requestForm.querySelector("[type=submit]");
        setButtonBusy(button, true, message("A enviar…", "Sending…"));
        try {
            await account.requestPasswordReset(email, english ? "en" : "pt-PT");
            requestForm.hidden = true;
            status.textContent = message(
                "Se o endereço puder receber a reposição, o pedido será processado por email quando o serviço estiver disponível. Verifica a caixa de entrada; a password principal e o cofre não serão alterados.",
                "If the address can receive a reset, the request will be processed by email when the service is available. Check your inbox; the master password and vault will not change.");
        } catch {
            status.textContent = message("Não foi possível concluir o pedido. Espera um pouco e tenta novamente.", "The request could not be completed. Wait a little and try again.");
        } finally {
            setButtonBusy(button, false);
        }
    });
}
