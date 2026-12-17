// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createAccountSession } from "./account-session.js";
import { drawQr } from "../ui/qr.js";
import { otpauthHref } from "./otpauth-href.js";
import { createAccountDeletionPanel } from "./account-deletion.js";
import { mountImageDropZone } from "../ui/image-drop-zone.js";

// /account: who is signed in, adding an authenticator, and signing out. Signing in itself happens on
// /vault, on the one screen that also unlocks the vault; both go through account-session.js.
export function createAccountPageCoordinator(root, dependencies = {}) {
    const account = dependencies.account ?? createAccountSession(dependencies);
    const elements = {
        loading: root.querySelector("[data-account-loading]"), anonymous: root.querySelector("[data-account-anonymous]"), authenticated: root.querySelector("[data-account-authenticated]"), description: root.querySelector("[data-account-description]"), status: root.querySelector("[data-account-status]"), logout: root.querySelector("[data-account-logout]"),
        emailSettings: root.querySelector("[data-account-email-settings]"), emailConfirmation: root.querySelector("[data-account-email-confirmation]"), emailConfirmationSubmit: root.querySelector("[data-account-email-confirmation-submit]"),
        emailVerificationResend: root.querySelector("[data-account-email-verification-resend]"),
        revokeOthers: root.querySelector("[data-account-revoke-others]"), recoveryTotp: root.querySelector("[data-account-recovery-totp]"), recoveryGenerate: root.querySelector("[data-account-recovery-generate]"), recoveryList: root.querySelector("[data-account-recovery-list]"),
        photo: root.querySelector("[data-account-photo]"), photoPlaceholder: root.querySelector("[data-account-photo-placeholder]"), photoZoneHost: root.querySelector("[data-account-photo-zone]"), photoRemove: root.querySelector("[data-account-photo-remove]"),
        totpBegin: root.querySelector("[data-account-totp-begin]"), enroll: root.querySelector("[data-account-enroll]"), qr: root.querySelector("[data-account-qr]"), totpSecret: root.querySelector("[data-account-totp-secret]"), totpLink: root.querySelector("[data-account-totp-link]"), enrollCode: root.querySelector("[data-account-enroll-code]"), enrollConfirm: root.querySelector("[data-account-enroll-confirm]")
    };
    const externalSection = root.querySelector("[data-account-external]");
    const externalList = root.querySelector("[data-account-external-list]");
    const externalCode = root.querySelector("[data-account-external-totp]");
    const externalStatus = root.querySelector("[data-account-external-status]");
    const EXTERNAL_NAMES = { google: "Google" };
    const deviceList = root.querySelector("[data-account-devices]");
    const deviceEmpty = root.querySelector("[data-account-devices-empty]");
    const recoveryConfirmation = root.querySelector("[data-account-recovery-confirm]");
    const recoveryHide = root.querySelector("[data-account-recovery-hide]");
    const enrollCancel = root.querySelector("[data-account-enroll-cancel]");
    const win = root.ownerDocument?.defaultView;
    const deletion = createAccountDeletionPanel(root, { account, onDeleted: () => render(false, "A conta foi eliminada. O cofre cifrado e os documentos guardados no servidor foram apagados.") });
    let busy = false;
    let photoZone = null;
    let generation = 0;
    let suspended = false;
    let disposed = false;
    let pendingEnrollment = null;
    let hasTotp = null;
    let pendingEmailConfirmation = null;

    function setBusy(value) {
        busy = value;
        for (const control of [elements.logout, elements.totpBegin, elements.enrollConfirm, elements.revokeOthers,
            elements.recoveryGenerate, elements.recoveryTotp, elements.enrollCode, recoveryConfirmation, recoveryHide, enrollCancel,
            elements.emailConfirmationSubmit, elements.emailVerificationResend, elements.photoRemove])
            if (control) control.disabled = value || suspended || disposed;
        photoZone?.setBusy(value || suspended || disposed);
        if (hasTotp === false) for (const control of [elements.recoveryGenerate, elements.recoveryTotp, recoveryConfirmation])
            if (control) control.disabled = true;
        elements.authenticated.setAttribute?.("aria-busy", String(value));
    }
    function renderTotpState(value) {
        hasTotp = value;
        if (elements.totpBegin) elements.totpBegin.hidden = value === true;
        const description = root.querySelector("[data-account-totp-description]");
        if (description) description.textContent = value === true
            ? "Ativo: usa-o para entrar e confirmar ações da conta."
            : "Configura o Authenticator para entrares com um código de seis dígitos.";
        const prerequisite = root.querySelector("[data-account-recovery-prerequisite]");
        if (prerequisite) prerequisite.hidden = value !== false;
    }
    function render(authenticated, message = "", totpState = null) {
        renderTotpState(totpState);
        root.dataset.accountState = authenticated ? "authenticated" : "anonymous";
        elements.loading.hidden = true;
        elements.anonymous.hidden = authenticated;
        elements.authenticated.hidden = !authenticated;
        if (elements.emailSettings) elements.emailSettings.hidden = !authenticated;
        elements.description.textContent = authenticated ? "" : "Entra na conta com a palavra-passe e o Authenticator ou com uma passkey.";
        if (!authenticated) { clearEnrollment(); clearRecoveryCodes(); clearProfilePhoto(); deletion.reset(); }
        else loadProfilePhoto(generation);
        elements.status.textContent = message;
    }
    const current = g => !disposed && !suspended && root.isConnected !== false && g === generation;
    const canAct = () => !busy && !disposed && !suspended && root.isConnected !== false && root.dataset.accountState === "authenticated";
    function showChecking() {
        clearProfilePhoto();
        root.dataset.accountState = "loading";
        elements.loading.hidden = false;
        elements.anonymous.hidden = elements.authenticated.hidden = true;
        elements.status.textContent = "";
    }
    async function refresh() {
        if (disposed || suspended || root.isConnected === false) return;
        const g = ++generation;
        clearEnrollment();
        clearRecoveryCodes();
        showChecking();
        setBusy(true);
        let message = "";
        try {
            // A ligação de confirmação traz o token no fragmento (nunca no servidor): é lido e apagado do histórico aqui.
            if (prepareEmailConfirmationFromLink()) message = elements.status.textContent;
            const state = typeof account.readVaultSession === "function" ? await account.readVaultSession()
                : { authenticated: await account.readSession(), hasTotp: null };
            if (current(g)) render(state.authenticated === true, message, state.hasTotp ?? null);
            if (current(g) && state.authenticated === true) await loadDevices(g);
            if (current(g) && state.authenticated === true) await loadExternal(g);
        }
        catch { if (current(g)) render(false, message || "Não foi possível verificar a sessão."); }
        finally { if (current(g)) setBusy(false); }
    }
    let photoVersion = 0;
    photoZone = elements.photoZoneHost && root.ownerDocument?.createElement
        ? mountImageDropZone(root.ownerDocument, elements.photoZoneHost, {
            types: ["image/jpeg", "image/png"], maxBytes: 2 * 1024 * 1024, shape: "circle",
            title: "Larga a fotografia aqui ou escolhe do dispositivo", previewLabel: "Pré-visualização da fotografia de perfil",
            onConfirm: file => saveProfilePhoto(file)
        }) : null;
    function clearProfilePhoto() {
        if (elements.photo) {
            elements.photo.onload = null;
            elements.photo.onerror = null;
            elements.photo.removeAttribute("src");
            elements.photo.hidden = true;
        }
        if (elements.photoPlaceholder) elements.photoPlaceholder.hidden = false;
        photoZone?.reset();
    }
    function loadProfilePhoto(g) {
        if (!elements.photo) return;
        clearProfilePhoto();
        elements.photo.onload = () => {
            if (current(g)) {
                elements.photo.hidden = false;
                if (elements.photoPlaceholder) elements.photoPlaceholder.hidden = true;
            }
        };
        elements.photo.onerror = () => { if (current(g)) clearProfilePhoto(); };
        elements.photo.src = `/api/account/profile/photo?v=${++photoVersion}`;
    }
    // A zona de carregar valida, mostra a pré-visualização (canvas) e só chama isto depois de «Usar esta imagem».
    async function saveProfilePhoto(file) {
        if (!canAct() || busy) throw new Error("Não foi possível guardar agora. Tenta novamente daqui a pouco.");
        const g = generation;
        setBusy(true);
        try {
            await account.replaceProfilePhoto(file);
            if (!current(g)) return;
            loadProfilePhoto(g);
            elements.status.textContent = "Fotografia de perfil atualizada.";
        } catch (error) {
            const message = error?.status === 413 || error?.status === 400
                ? (error.message || "A fotografia não foi aceite.") : "Não foi possível guardar a fotografia. Tenta novamente.";
            if (current(g)) elements.status.textContent = message;
            throw new Error(message);
        } finally { if (current(g)) setBusy(false); }
    }
    async function removeProfilePhoto() {
        if (!canAct() || busy) return;
        const g = generation;
        setBusy(true);
        try {
            await account.removeProfilePhoto();
            if (!current(g)) return;
            clearProfilePhoto();
            elements.status.textContent = "Fotografia removida. Está a ser usado o avatar predefinido.";
        } catch { if (current(g)) elements.status.textContent = "Não foi possível remover a fotografia."; }
        finally { if (current(g)) setBusy(false); }
    }
    // Registering an authenticator from an authenticated session. The secret is on screen only
    // while the user is registering.
    function clearEnrollment() {
        pendingEnrollment = null;
        for (const selector of ["[data-account-enroll-proof-code]", "[data-account-enroll-proof-recovery]"]) {
            const proof = root.querySelector(selector);
            if (proof) proof.value = "";
        }
        elements.qr?.replaceChildren();
        if (elements.totpSecret) elements.totpSecret.textContent = "";
        elements.totpLink?.removeAttribute("href");
        if (elements.enrollCode) elements.enrollCode.value = "";
        if (elements.enroll) elements.enroll.hidden = true;
    }
    function clearRecoveryCodes() {
        if (elements.recoveryTotp) elements.recoveryTotp.value = "";
        elements.recoveryList?.replaceChildren();
        if (elements.recoveryList) elements.recoveryList.hidden = true;
        if (recoveryHide) recoveryHide.hidden = true;
        if (recoveryConfirmation) recoveryConfirmation.checked = false;
    }
    // Instalações Desktop ligadas: o limite por conta é aplicado no servidor; aqui o utilizador liberta um lugar.
    // ADR-0111: ligar e desligar Google. A secção só aparece se o servidor tiver o fornecedor configurado.
    const EXTERNAL_MESSAGES = Object.freeze({
        linked: "Conta ligada. Já podes entrar com ela (o código do Authenticator continua a ser pedido).",
        conflict: "Essa conta externa já está ligada a outra conta PocketVault, ou esta conta já tem esse fornecedor.",
        failed: "Não foi possível ligar a conta externa. Tenta novamente."
    });
    async function loadExternal(g) {
        if (!externalSection || !externalList || typeof account.listExternalProviders !== "function") return;
        let providers = [];
        try { providers = await account.listExternalProviders(); } catch { return; }
        if (!current(g)) return;
        externalSection.hidden = providers.length === 0;
        externalList.replaceChildren();
        for (const item of providers) {
            const row = root.ownerDocument.createElement("li");
            const label = root.ownerDocument.createElement("span");
            label.textContent = `${EXTERNAL_NAMES[item.provider]}: ${item.linked ? "ligada" : "não ligada"}`;
            const button = root.ownerDocument.createElement("button");
            button.type = "button";
            button.className = "account-button";
            button.textContent = item.linked ? "Desligar" : "Ligar";
            button.addEventListener("click", () => void toggleExternal(item));
            row.append(label, " ", button);
            externalList.append(row);
        }
        const hash = win?.location?.hash ?? "";
        const match = /^#external=(linked|conflict|failed)$/.exec(hash);
        if (match && externalStatus) {
            externalStatus.textContent = EXTERNAL_MESSAGES[match[1]];
            win.history?.replaceState?.(null, "", win.location.pathname + win.location.search);
        }
    }
    async function toggleExternal(item) {
        const code = externalCode?.value?.trim() ?? "";
        if (!/^[0-9]{6}$/.test(code)) { if (externalStatus) externalStatus.textContent = "Escreve o código de seis dígitos do Authenticator."; externalCode?.focus?.(); return; }
        if (externalCode) externalCode.value = "";
        try {
            if (item.linked) {
                await account.unlinkExternal(item.provider, code);
                if (externalStatus) externalStatus.textContent = "Conta desligada.";
                await loadExternal(generation);
            } else {
                win.location.assign(await account.startExternal(item.provider, "link", code));
            }
        } catch { if (externalStatus) externalStatus.textContent = "Não foi possível concluir. Confirma o código e tenta novamente."; }
    }

    async function loadDevices(g) {
        if (!deviceList || typeof account.listDesktopClients !== "function") return;
        let clients;
        try { clients = await account.listDesktopClients(); } catch { if (current(g)) elements.status.textContent = "Não foi possível carregar as instalações Desktop."; return; }
        if (!current(g)) return;
        const document = root.ownerDocument;
        deviceList.replaceChildren(...clients.map(client => {
            const item = document.createElement("li");
            const name = document.createElement("span");
            name.textContent = client.displayName;
            const remove = document.createElement("button");
            remove.type = "button";
            remove.className = "account-button";
            remove.textContent = "Remover";
            remove.setAttribute("aria-label", `Remover a instalação ${client.displayName}`);
            remove.addEventListener("click", () => void removeDevice(client));
            item.append(name, remove);
            return item;
        }));
        if (deviceEmpty) deviceEmpty.hidden = clients.length > 0;
    }
    async function removeDevice(client) {
        if (!canAct() || !(win?.confirm?.(`Remover a instalação «${client.displayName}»? Deixa de sincronizar até ser ligada de novo.`) ?? true)) return;
        const g = generation;
        setBusy(true);
        try {
            await account.revokeDesktopClient(client.clientId);
            if (!current(g)) return;
            elements.status.textContent = "Instalação removida. Já podes ligar outra.";
            await loadDevices(g);
        } catch { if (current(g)) elements.status.textContent = "Não foi possível remover a instalação."; }
        finally { if (current(g)) setBusy(false); }
    }
    async function revokeOtherSessions() {
        if (!canAct()) return;
        const g = generation;
        setBusy(true);
        elements.status.textContent = "A terminar outras sessões…";
        try {
            const count = await account.revokeOtherSessions();
            if (!current(g)) return;
            elements.status.textContent = count === 1 ? "Terminaste 1 sessão." : `Terminaste ${count} sessões.`;
        } catch { if (current(g)) elements.status.textContent = "Não foi possível terminar as outras sessões."; }
        finally { if (current(g)) setBusy(false); }
    }
    async function generateRecoveryCodes() {
        if (!canAct() || hasTotp === false) return;
        const code = elements.recoveryTotp.value;
        elements.recoveryTotp.value = "";
        if (!recoveryConfirmation?.checked) { elements.status.textContent = "Confirma que os códigos anteriores vão deixar de funcionar."; return; }
        if (!code.trim()) { elements.status.textContent = "Escreve o código atual do Authenticator."; return; }
        clearRecoveryCodes();
        const g = generation;
        setBusy(true);
        elements.status.textContent = "A gerar os códigos de recuperação…";
        try {
            const codes = await account.issueRecoveryCodes(code);
            if (!current(g)) return;
            recoveryConfirmation.checked = false;
            const document = root.ownerDocument;
            const items = codes.map(value => {
                const item = document.createElement("li");
                item.textContent = value;
                return item;
            });
            elements.recoveryList.replaceChildren(...items);
            elements.recoveryList.hidden = false;
            if (recoveryHide) recoveryHide.hidden = false;
            elements.status.textContent = "Códigos apresentados uma vez. Guarda-os antes de sair desta página.";
        } catch { if (current(g)) elements.status.textContent = "Não foi possível gerar os códigos. Confirma o Authenticator e tenta novamente."; }
        finally { if (current(g)) setBusy(false); }
    }
    async function beginEnrollment() {
        if (!canAct() || hasTotp === true || !elements.enroll) return;
        clearEnrollment();
        const g = generation;
        setBusy(true);
        elements.status.textContent = "A preparar a configuração do Authenticator…";
        try {
            const started = await account.beginEnrollment();
            if (!current(g)) return;
            if (!drawQr(elements.qr, started.qr, root.ownerDocument)) throw new Error("Request failed.");
            pendingEnrollment = started.enrollmentId;
            elements.totpSecret.textContent = started.secret.match(/.{1,4}/g).join(" ");
            { const href = otpauthHref(started.uri); if (href) elements.totpLink.setAttribute("href", href); else elements.totpLink.removeAttribute("href"); }
            elements.enroll.hidden = false;
        } catch {
            if (!current(g)) return;
            clearEnrollment();
            elements.status.textContent = "Não foi possível começar o registo.";
        }
        finally { if (current(g)) setBusy(false); }
    }
    async function confirmEnrollment() {
        if (!canAct() || pendingEnrollment === null) return;
        const code = elements.enrollCode.value;
        elements.enrollCode.value = "";
        // Prova do fator atual: lida e apagada do DOM antes do pedido; nunca guardada.
        const proofCode = root.querySelector("[data-account-enroll-proof-code]");
        const proofRecovery = root.querySelector("[data-account-enroll-proof-recovery]");
        const currentCode = proofCode?.value ?? "";
        const recoveryCode = proofRecovery?.value ?? "";
        if (proofCode) proofCode.value = "";
        if (proofRecovery) proofRecovery.value = "";
        if (!code.trim()) { elements.status.textContent = "Escreve o código que o Authenticator mostra."; return; }
        const g = generation;
        setBusy(true);
        elements.status.textContent = "A confirmar o Authenticator…";
        try {
            await account.confirmEnrollment(pendingEnrollment, code, currentCode, recoveryCode);
            if (!current(g)) return;
            clearEnrollment();
            renderTotpState(true);
            elements.status.textContent = "Authenticator registado. Usa o código com a palavra-passe da conta ao entrar.";
        } catch { if (current(g)) elements.status.textContent = "O código não foi aceite. Confirma a hora do telemóvel e tenta o código seguinte."; }
        finally { if (current(g)) setBusy(false); }
    }
    async function logout() {
        if (!canAct()) return;
        clearEnrollment();
        clearRecoveryCodes();
        const g = generation;
        setBusy(true);
        elements.status.textContent = "A terminar a sessão…";
        try {
            await account.signOut();
            if (!current(g)) return;
            render(false);
        } catch {
            if (!current(g)) return;
            clearEnrollment();
            clearRecoveryCodes();
            elements.status.textContent = "Não foi possível terminar a sessão. Tenta novamente.";
        }
        finally { if (current(g)) setBusy(false); }
    }
    function hideRecoveryCodes() {
        if (!canAct()) return;
        clearRecoveryCodes();
        elements.status.textContent = "Códigos ocultados neste browser.";
        elements.recoveryGenerate?.focus?.();
    }
    function closeEnrollment() {
        if (!canAct()) return;
        clearEnrollment();
        elements.status.textContent = "Configuração fechada neste browser.";
        elements.totpBegin?.focus?.();
    }
    function prepareEmailConfirmationFromLink() {
        const location = dependencies.location ?? globalThis.location;
        const history = dependencies.history ?? globalThis.history;
        const match = /^#(verify|change-email)=(.*)$/.exec(location?.hash ?? "");
        if (!match) return false;
        history.replaceState(null, "", `${location.pathname}${location.search}`);
        if (!/^[A-Za-z0-9_-]{43}$/.test(match[2])) {
            elements.status.textContent = "Esta ligação de confirmação é inválida ou expirou.";
            return true;
        }
        pendingEmailConfirmation = { token: match[2], purpose: match[1] };
        if (elements.emailConfirmation) elements.emailConfirmation.hidden = false;
        elements.status.textContent = "Confirma a ação para concluir a verificação do endereço de email.";
        return true;
    }
    async function confirmEmailFromLink() {
        if (busy || pendingEmailConfirmation === null) return false;
        setBusy(true);
        try {
            const purpose = pendingEmailConfirmation.purpose;
            await account.confirmEmail(pendingEmailConfirmation.token, purpose);
            elements.emailConfirmation.hidden = true;
            pendingEmailConfirmation = null;
            const authenticated = await account.readSession().catch(() => false);
            const message = purpose === "verify" ? "Email confirmado." : "Endereço de email atualizado.";
            render(authenticated, authenticated ? message : `${message} Para continuar, entra novamente.`);
        } catch { elements.status.textContent = "Não foi possível confirmar esta ligação. Pede outra e tenta novamente."; }
        finally { setBusy(false); }
        return true;
    }
    async function resendEmailVerification() {
        if (busy) return;
        setBusy(true);
        try {
            await account.requestEmailVerification();
            elements.status.textContent = "Se houver uma confirmação pendente, será enviada uma nova ligação.";
        } catch { elements.status.textContent = "Não foi possível pedir uma nova ligação. Tenta novamente mais tarde."; }
        finally { setBusy(false); }
    }
    function suspend() {
        generation += 1;
        suspended = true;
        clearEnrollment();
        clearRecoveryCodes();
        showChecking();
        setBusy(false);
    }
    function resume(event) {
        if (disposed || !event.persisted) return;
        suspended = false;
        void refresh();
    }
    const bindings = [
        [elements.logout, "click", () => void logout()],
        [elements.revokeOthers, "click", () => void revokeOtherSessions()],
        [elements.recoveryGenerate, "click", () => void generateRecoveryCodes()],
        [elements.totpBegin, "click", () => void beginEnrollment()],
        [elements.enrollConfirm, "click", () => void confirmEnrollment()],
        [recoveryHide, "click", hideRecoveryCodes],
        [enrollCancel, "click", closeEnrollment],
        [elements.emailConfirmationSubmit, "click", () => confirmEmailFromLink()],
        [elements.emailVerificationResend, "click", () => resendEmailVerification()],
        [elements.photoRemove, "click", () => void removeProfilePhoto()],
        [win, "pagehide", suspend],
        [win, "pageshow", resume]
    ];
    for (const [target, event, handler] of bindings) target?.addEventListener(event, handler);
    return Object.freeze({ refresh, beginEnrollment, confirmEnrollment, generateRecoveryCodes, revokeOtherSessions, logout,
        hideRecoveryCodes, closeEnrollment, confirmEmailFromLink, resendEmailVerification,
        dispose() {
            if (disposed) return;
            deletion.dispose();
            suspend();
            disposed = true;
            for (const [target, event, handler] of bindings) target?.removeEventListener?.(event, handler);
        },
        get isBusy() { return busy; }
    });
}
