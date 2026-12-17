// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Eliminação da conta (RGPD art. 17, ADR-0080): painel de confirmação forte. Pede a password da conta, o código do
// Authenticator (ou um código de recuperação) e a frase escrita. Os valores são lidos e apagados dos campos antes do
// pedido e nunca guardados. Só usa textContent: nada aqui interpreta HTML.
export const DELETE_ACCOUNT_PHRASE = "ELIMINAR A MINHA CONTA";

const MESSAGES = Object.freeze({
    phrase: "Escreve exatamente a frase de confirmação.",
    password: "Escreve a palavra-passe da conta.",
    factor: "Escreve o código do Authenticator ou, em alternativa, um código de recuperação (não os dois).",
    working: "A eliminar a conta…",
    rejected: "Não foi possível confirmar. Verifica a palavra-passe, o código e a frase e tenta novamente.",
    locked: "Demasiadas tentativas. Aguarda alguns minutos antes de tentar novamente.",
    unavailable: "O serviço não está disponível neste momento e nada foi apagado. Tenta novamente daqui a pouco.",
    failed: "Não foi possível eliminar a conta. Nada foi apagado. Tenta novamente."
});

export function createAccountDeletionPanel(root, dependencies = {}) {
    const account = dependencies.account;
    const onDeleted = dependencies.onDeleted ?? (() => {});
    const q = name => root.querySelector(`[data-account-delete-${name}]`);
    const elements = {
        panel: root.querySelector("[data-account-delete]"), open: q("open"), form: q("form"), password: q("password"), totp: q("totp"),
        recovery: q("recovery"), phrase: q("phrase"), submit: q("submit"), cancel: q("cancel"), status: q("status")
    };
    let busy = false;
    let disposed = false;
    let generation = 0;

    function setState(state) {
        if (elements.panel) elements.panel.dataset.deleteState = state;
    }
    function say(message) {
        if (elements.status) elements.status.textContent = message;
    }
    function setBusy(value) {
        busy = value;
        for (const control of [elements.open, elements.password, elements.totp, elements.recovery, elements.phrase, elements.submit, elements.cancel])
            if (control) control.disabled = value || disposed;
        elements.form?.setAttribute?.("aria-busy", String(value));
    }
    function clearFields() {
        for (const field of [elements.password, elements.totp, elements.recovery, elements.phrase])
            if (field) field.value = "";
    }
    function close(message) {
        generation += 1;
        clearFields();
        if (elements.form) elements.form.hidden = true;
        if (elements.open) { elements.open.hidden = false; elements.open.setAttribute?.("aria-expanded", "false"); }
        setState("idle");
        say(message);
    }
    function open() {
        if (busy || disposed || !elements.form) return;
        clearFields();
        elements.form.hidden = false;
        elements.open?.setAttribute?.("aria-expanded", "true");
        if (elements.open) elements.open.hidden = true;
        setState("confirming");
        say("");
        elements.password?.focus?.();
    }
    function cancel() {
        if (busy || disposed) return;
        close("Eliminação cancelada. A conta não foi alterada.");
        elements.open?.focus?.();
    }
    function phraseMatches(value) {
        return value.trim().toUpperCase() === DELETE_ACCOUNT_PHRASE;
    }
    async function submit() {
        if (busy || disposed) return;
        const password = elements.password?.value ?? "";
        const totpCode = (elements.totp?.value ?? "").trim();
        const recoveryCode = (elements.recovery?.value ?? "").trim();
        const confirmation = elements.phrase?.value ?? "";
        if (!password) { say(MESSAGES.password); elements.password?.focus?.(); return; }
        if ((totpCode === "") === (recoveryCode === "")) { say(MESSAGES.factor); elements.totp?.focus?.(); return; }
        if (!phraseMatches(confirmation)) { say(MESSAGES.phrase); elements.phrase?.focus?.(); return; }
        const g = ++generation;
        // Lidos acima; apagados dos campos antes de qualquer espera (nada fica no DOM durante o pedido).
        clearFields();
        setBusy(true);
        setState("working");
        say(MESSAGES.working);
        try {
            await account.deleteAccount({ currentPassword: password, totpCode: totpCode || null, recoveryCode: recoveryCode || null, confirmation });
            if (disposed || g !== generation) return;
            setBusy(false);
            close("");
            setState("done");
            onDeleted();
        } catch (error) {
            if (disposed || g !== generation) return;
            setBusy(false);
            setState("confirming");
            const status = error?.status;
            say(status === 429 ? MESSAGES.locked : status === 503 ? MESSAGES.unavailable : status === 400 ? MESSAGES.rejected : MESSAGES.failed);
            elements.password?.focus?.();
        }
    }

    const bindings = [
        [elements.open, "click", () => open()],
        [elements.cancel, "click", () => cancel()],
        [elements.submit, "click", () => void submit()]
    ];
    for (const [target, event, handler] of bindings) target?.addEventListener(event, handler);
    close("");
    return Object.freeze({
        open, cancel, submit,
        reset() { if (!busy) close(""); },
        dispose() {
            if (disposed) return;
            disposed = true;
            clearFields();
            for (const [target, event, handler] of bindings) target?.removeEventListener?.(event, handler);
        },
        get isBusy() { return busy; }
    });
}
