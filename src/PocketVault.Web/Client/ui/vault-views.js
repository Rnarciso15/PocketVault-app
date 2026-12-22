// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Vistas Perfil e Definições dentro do cofre. O conteúdo nasce de um <template> a cada visita e é removido ao sair ou ao
// bloquear: códigos de recuperação, segredo do Authenticator e passwords escritas nunca ficam escondidos na página.
import { t } from "../i18n/i18n.js";
import { mountGenerator } from "./generator-view.js";
import { mountTransfer } from "./transfer-view.js";

// Ações sensíveis: cada uma abre numa janela própria. A secção muda de sítio sem sair da página da conta, que continua
// a encontrar os seus elementos; ao sair da vista ou bloquear, tudo é removido.
const SENSITIVE = Object.freeze(["account-totp-title", "account-recovery-title", "account-delete-title"]);

function intoDialogs(page) {
    const doc = page.ownerDocument;
    for (const id of SENSITIVE) {
        const section = page.querySelector(`[aria-labelledby="${id}"]`);
        const heading = section?.querySelector(`#${id}`);
        if (!section || !heading) continue;
        const holder = doc.createElement("div");
        holder.className = section.className;
        const tab = section.getAttribute("data-account-tab");
        if (tab) holder.setAttribute("data-account-tab", tab);
        const open = doc.createElement("button");
        open.type = "button";
        open.className = "account-button";
        open.textContent = heading.textContent;
        const dialog = doc.createElement("dialog");
        dialog.className = "pv-vault-dialog pv-sensitive";
        dialog.setAttribute("aria-labelledby", id);
        const close = doc.createElement("button");
        close.type = "button";
        close.className = "pv-button pv-sensitive__close";
        close.textContent = t("Fechar");
        open.addEventListener("click", () => dialog.showModal());
        close.addEventListener("click", () => dialog.close());
        section.before(holder);
        dialog.append(section, close);
        holder.append(open, dialog);
    }
}

export function createVaultViews(root, { mountAccount, mountName, readName, mountPreferences, prepare = () => {} }) {
    const section = root.querySelector("[data-vault-screen]");
    const template = root.querySelector("[data-vault-screen-template]");
    const host = section?.querySelector("[data-vault-screen-host]");
    if (!section || !template || !host) return null;
    const title = section.querySelector("[data-vault-screen-title]");
    const tabs = section.querySelector("[data-vault-screen-tabs]");
    const summaryList = section.querySelector("[data-vault-screen-summary]");
    const photo = root.querySelector("[data-vault-identity-photo]");
    const placeholder = root.querySelector("[data-vault-identity-placeholder]");
    const nameLabel = root.querySelector("[data-vault-identity-name]");
    let account = null;
    let generator = null;
    let transfer = null;
    let identityRequest = 0;

    function mount() {
        if (account) return;
        host.append(template.content.cloneNode(true));
        const page = host.querySelector("[data-account-page]");
        prepare(page);
        const preferenceHost = page.querySelector("[data-vault-preferences]");
        if (preferenceHost) mountPreferences?.(preferenceHost);
        intoDialogs(page);
        const nameHost = page.querySelector("[data-account-profile-name]");
        const profileName = nameHost ? mountName(nameHost) : null;
        account = mountAccount(page, { onEmailConfirmed: () => void profileName?.reload() });
        const danger = page.querySelector("[data-account-danger]");
        if (danger) danger.open = true;
        void account.refresh();
    }

    function unmount() {
        account?.dispose();
        account = null;
        generator?.dispose();
        generator = null;
        transfer?.dispose();
        transfer = null;
        host.replaceChildren();
    }

    function showTool(view, heading) {
        unmount();
        section.hidden = false;
        section.dataset.tab = view;
        root.dataset.vaultPanel = view;
        title.textContent = t(heading);
        tabs.hidden = true;
        summaryList.hidden = true;
    }

    function show(view, { tab, summary = {}, copy, importer } = {}) {
        if (view === "generator") {
            showTool(view, "Gerador de passwords");
            generator = mountGenerator(host, { copy });
            return;
        }
        if (view === "transfer") {
            showTool(view, "Importar e exportar");
            transfer = mountTransfer(host, importer);
            return;
        }
        if (generator || transfer) unmount();
        mount();
        const current = view === "profile" ? "profile" : tab;
        section.hidden = false;
        section.dataset.tab = current;
        root.dataset.vaultPanel = view;
        title.textContent = t(view === "profile" ? "Perfil" : "Definições");
        tabs.hidden = view === "profile";
        tabs.dataset.active = current;
        for (const button of tabs.querySelectorAll("[data-vault-settings-tab]"))
            button.setAttribute("aria-pressed", String(button.dataset.vaultSettingsTab === current));
        summaryList.hidden = view !== "profile";
        for (const [key, value] of Object.entries(summary)) {
            const cell = summaryList.querySelector(`[data-vault-summary="${key}"]`);
            if (cell) cell.textContent = String(value);
        }
    }

    function close() {
        unmount();
        section.hidden = true;
        delete root.dataset.vaultPanel;
    }

    function clearIdentity() {
        identityRequest += 1;
        if (nameLabel) nameLabel.textContent = t("Perfil");
        if (photo) { photo.onload = photo.onerror = null; photo.removeAttribute("src"); photo.hidden = true; }
        if (placeholder) placeholder.hidden = false;
    }

    // Avatar e nome no fundo do menu. Sem fotografia ou sem rede fica o ícone e a palavra «Perfil».
    async function loadIdentity() {
        clearIdentity();
        const request = identityRequest;
        if (photo) {
            photo.onload = () => { photo.hidden = false; if (placeholder) placeholder.hidden = true; };
            photo.onerror = () => { photo.hidden = true; };
            photo.src = "/api/account/profile/photo";
        }
        try {
            const profile = await readName();
            if (request === identityRequest && profile?.displayName && nameLabel) nameLabel.textContent = profile.displayName;
        } catch { /* fica «Perfil» */ }
    }

    return Object.freeze({ show, close, loadIdentity, clearIdentity });
}
