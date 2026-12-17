// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { CONFIGURED_SERVER_ORIGIN, exactOriginPattern, normalizeServerOrigin } from "../auth/server-origin.js";
import { accountStatusLabel, vaultStatusLabel } from "./status-labels.js";
import { generatePassword } from "./password-generator.js";
import { createInlineIconSettings } from "./inline-icon-settings.js";
import { createSavePromptSettings } from "./save-prompt-settings.js";
import { renderServiceIcon } from "../../../../branding/services/service-icon.js";
import { localizeDocument, t } from "../i18n/i18n.js";

localizeDocument(document);

const accountStatus = document.querySelector("#account-status");
const vaultStatus = document.querySelector("#vault-status");
const login = document.querySelector("#login");
const logout = document.querySelector("#logout");
const vaultList = document.querySelector("#vault-list");
const vaultListLabel = document.querySelector("#vault-list-label");
const vaultSummary = document.querySelector("#vault-summary");
const prepare = document.querySelector("#prepare");
const unlockForm = document.querySelector("#unlock-form");
const passwordInput = document.querySelector("#master-password");
const passwordField = document.querySelector("#password-field");
const passwordReveal = document.querySelector("#password-reveal");
const passwordRevealShow = document.querySelector("#password-reveal-show");
const passwordRevealHide = document.querySelector("#password-reveal-hide");
const lock = document.querySelector("#lock");
const message = document.querySelector("#message");
const vaultMode = document.querySelector("#vault-mode");
const modeMessage = document.querySelector("#mode-message");
const credentialsList = document.querySelector("#credentials-list");
const credentialsStatus = document.querySelector("#credentials-status");
const allowSubdomains = document.querySelector("#allow-subdomains");
const passwordLength = document.querySelector("#password-length");
const excludeAmbiguous = document.querySelector("#exclude-ambiguous");
const generatePasswordButton = document.querySelector("#generate-password");
const copyPasswordButton = document.querySelector("#copy-password");
const generatedPassword = document.querySelector("#generated-password");
const generatorStatus = document.querySelector("#generator-status");
const passwordLengthValue = document.querySelector("#password-length-value");
const credentialActionStatus = document.querySelector("#credential-action-status");
const websiteHost = document.querySelector("#website-host");
const searchForm = document.querySelector("#search-form");
const searchInput = document.querySelector("#search-input");
const searchPanel = document.querySelector("#search-panel");
const searchStatus = document.querySelector("#search-status");
const searchResults = document.querySelector("#search-results");
const searchClear = document.querySelector("#search-clear");
const unlockProgress = document.querySelector("#unlock-progress");
const unlockProgressText = document.querySelector("#unlock-progress-text");
const unlockButton = document.querySelector("#unlock");
const signedOutState = document.querySelector("#signed-out-state");
const authenticatedState = document.querySelector("#authenticated-state");
const lockedVaultView = document.querySelector("#vault-locked-view");
const unlockedVaultView = document.querySelector("#vault-unlocked-view");
const credentialViews = {
    credentials: document.querySelector("#view-credentials"),
    generator: document.querySelector("#view-generator"),
    settings: document.querySelector("#view-settings")
};
const navigationButtons = {
    credentials: document.querySelector("#nav-credentials"),
    generator: document.querySelector("#nav-generator"),
    settings: document.querySelector("#nav-settings")
};
// O indicador de espera só aparece passado este tempo, para não piscar em respostas rápidas (princípio 2, docs/ux).
const BUSY_INDICATOR_DELAY_MS = 175;
let generation = 0;
let prepared = null;
let preparedExpiresAt = null;
let vaultCount = 0;
let vaultState = null;
// Com um só cofre a preparação é automática; este sinal devolve o botão «Preparar desbloqueio» depois de cancelar,
// bloquear, falhar ou expirar, para não haver pedidos ao servidor sem ação da pessoa.
let manualPrepare = false;
let preparation = null;
let busyTimer = null;
let unlocking = null;
let selectionEpoch = 0;
let isAuthenticated = false;
let selectedMode = "WEB";
let preparedAuthorization = null;
let activeView = "credentials";

function setPasswordVisibility(showing) {
    passwordInput.type = showing ? "text" : "password";
    // Nome constante e estado só em aria-pressed (mudar os dois fazia o leitor de ecrã dizer «Ocultar…, premido»).
    const label = t("showMasterPassword");
    passwordReveal.setAttribute("aria-label", label);
    passwordReveal.setAttribute("aria-pressed", String(showing));
    passwordReveal.title = label;
    passwordRevealShow.hidden = showing;
    passwordRevealHide.hidden = !showing;
}

function clearPassword() {
    passwordInput.value = "";
    setPasswordVisibility(false);
}

function setBusy(text) {
    clearTimeout(busyTimer);
    busyTimer = null;
    if (!unlockProgress) return;
    unlockProgress.hidden = true;
    if (text) {
        busyTimer = setTimeout(() => {
            busyTimer = null;
            if (unlockProgressText) unlockProgressText.textContent = text;
            unlockProgress.hidden = false;
        }, BUSY_INDICATOR_DELAY_MS);
    }
}

function setUnlockControls(enabled) {
    passwordInput.disabled = !enabled;
    if (unlockButton) unlockButton.disabled = !enabled;
    if (enabled) unlockForm.setAttribute("aria-busy", "false");
    else unlockForm.setAttribute("aria-busy", "true");
}

function applyPrepareVisibility() {
    prepare.hidden = vaultCount === 1 && !manualPrepare;
}

setPasswordVisibility(false);
passwordReveal.addEventListener("click", () => { if (!passwordInput.disabled) setPasswordVisibility(passwordInput.type === "password"); });
passwordField.addEventListener("focusout", event => { if (!passwordField.contains(event.relatedTarget)) setPasswordVisibility(false); });
document.addEventListener("visibilitychange", () => { if (document.visibilityState === "hidden") setPasswordVisibility(false); });

function request(type, fields = {}) {
    return chrome.runtime.sendMessage({ protocolVersion: 1, requestId: `popup_${crypto.randomUUID()}`, type, ...fields });
}

function setActiveView(view) {
    activeView = Object.hasOwn(credentialViews, view) ? view : "credentials";
    for (const [name, element] of Object.entries(credentialViews)) {
        if (element) element.hidden = name !== activeView;
        const button = navigationButtons[name];
        if (!button) continue;
        button.className = name === activeView ? "nav-button is-active" : "nav-button";
        if (name === activeView) button.setAttribute?.("aria-current", "page");
        else button.removeAttribute?.("aria-current");
    }
}

for (const [view, button] of Object.entries(navigationButtons)) {
    button?.addEventListener("click", () => setActiveView(view));
}

async function prepareAuthorizationIfPermitted() {
    try {
        const origin = normalizeServerOrigin(CONFIGURED_SERVER_ORIGIN);
        if (!await chrome.permissions.contains({ origins: [exactOriginPattern(origin)] })) return null;
        const result = await request("AUTH_START");
        if (!result?.ok || typeof result.operationId !== "string" || typeof result.authorizationUrl !== "string" || !Number.isSafeInteger(result.expiresAt)) return null;
        const authorizationUrl = new URL(result.authorizationUrl);
        if (authorizationUrl.origin !== origin || authorizationUrl.pathname !== "/connect/authorize" || authorizationUrl.username || authorizationUrl.password || authorizationUrl.hash) {
            void request("AUTH_CANCEL", { operationId: result.operationId });
            return null;
        }
        return result;
    } catch { return null; }
}

void prepareAuthorizationIfPermitted().then(result => { preparedAuthorization = result; });

function setAccount(state) {
    isAuthenticated = state === "AUTHENTICATED";
    accountStatus.textContent = accountStatusLabel(state);
    login.hidden = isAuthenticated;
    logout.hidden = !isAuthenticated;
    if (signedOutState) signedOutState.hidden = isAuthenticated;
    if (authenticatedState) authenticatedState.hidden = !isAuthenticated;
    vaultList.disabled = !isAuthenticated;
    prepare.disabled = !isAuthenticated || !vaultList.value;
}

function setMode(result) {
    selectedMode = result?.mode === "DESKTOP" ? "DESKTOP" : "WEB";
    const desktopAvailable = result?.available?.desktop === true;
    if (!vaultMode) return;
    vaultMode.value = selectedMode;
    vaultMode.querySelector('option[value="DESKTOP"]').disabled = !desktopAvailable;
    modeMessage.textContent = selectedMode === "DESKTOP" ? t("modeDesktopNote") : "";
}

function setVaultStatus(state) {
    vaultStatus.textContent = vaultStatusLabel(state);
    if (lockedVaultView) lockedVaultView.hidden = !isAuthenticated || state === "UNLOCKED";
    if (unlockedVaultView) unlockedVaultView.hidden = !isAuthenticated || state !== "UNLOCKED";
    vaultState = state;
    if (state === "UNLOCKING") setBusy(t("unlockProgress"));
    else if (!preparation) setBusy(null);
    if (lock) lock.hidden = state !== "UNLOCKED";
    if (state !== "UNLOCKED") {
        credentialsList?.replaceChildren();
        if (credentialsStatus) credentialsStatus.textContent = t("unlockToSearch");
        if (credentialActionStatus) credentialActionStatus.textContent = "";
        if (websiteHost) websiteHost.textContent = t("currentHttpsPage");
    }
}

// Feedback curto e temporário: o estado de sucesso não fica permanentemente visível.
let flashTimer = 0;
function flash(text, isError = false) {
    if (!credentialActionStatus) return;
    credentialActionStatus.textContent = text;
    credentialActionStatus.classList.toggle("is-error", isError);
    clearTimeout(flashTimer);
    flashTimer = setTimeout(() => { credentialActionStatus.textContent = ""; credentialActionStatus.classList.remove("is-error"); }, isError ? 6000 : 3000);
}

function flashButton(button, text) {
    const original = button.textContent;
    button.textContent = text;
    button.classList.add("is-done");
    setTimeout(() => { button.textContent = original; button.classList.remove("is-done"); }, 1800);
}

function svgIcon(...paths) {
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("focusable", "false");
    for (const d of paths) { const path = document.createElementNS("http://www.w3.org/2000/svg", "path"); path.setAttribute("d", d); svg.append(path); }
    return svg;
}
const dotsIcon = () => svgIcon("M5 12h.01M12 12h.01M19 12h.01");

function menuItem(label, iconPath) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "menu-item";
    button.setAttribute("role", "menuitem");
    button.append(svgIcon(iconPath), document.createTextNode(label));
    return button;
}

function closeOpenMenus() {
    for (const item of credentialsList.querySelectorAll("li")) item.dispatchEvent(new Event("pv-close-menu"));
}
document.addEventListener("click", closeOpenMenus);

function clearSearch() {
    if (searchInput) searchInput.value = "";
    if (searchResults) searchResults.replaceChildren();
    if (searchStatus) searchStatus.textContent = "";
    if (searchPanel) searchPanel.hidden = true;
    credentialsList?.removeAttribute("hidden");
    credentialsStatus?.removeAttribute("hidden");
}

function searchResultItem(credential) {
    const item = document.createElement("li");
    const identity = document.createElement("div");
    identity.className = "credential-identity";
    const icon = document.createElement("span");
    renderServiceIcon(icon, document, credential.name, credential.credentialHost, { assetBase: new URL("../service-icons/", import.meta.url).href });
    const name = document.createElement("strong");
    name.textContent = credential.name;
    const detail = document.createElement("span");
    detail.textContent = [credential.username || t("noUsername"), credential.credentialHost].filter(Boolean).join(" · ");
    identity.append(icon, name, detail);
    // Copiar é a única ação: preencher só é oferecido para o site aberto (lista acima), nunca para outro site.
    const copyUsername = document.createElement("button");
    copyUsername.type = "button";
    copyUsername.className = "button";
    copyUsername.textContent = t("copyUsername");
    copyUsername.disabled = !credential.username;
    copyUsername.addEventListener("click", async () => {
        try { await navigator.clipboard.writeText(credential.username); flash(t("usernameCopied")); }
        catch { flash(t("usernameCopyFailed"), true); }
    });
    const copyPassword = document.createElement("button");
    copyPassword.type = "button";
    copyPassword.className = "button button-primary";
    copyPassword.textContent = t("copyPassword");
    copyPassword.addEventListener("click", async () => {
        copyPassword.disabled = true;
        flash(t("authorisingCopy"));
        try {
            if (!await chrome.permissions.request({ permissions: ["clipboardWrite"] })) throw new Error();
            const response = await request("COPY_SEARCH_PASSWORD", { vaultId: vaultList.value, entryId: credential.entryId });
            if (response?.ok !== true || response.state !== "COPIED") throw new Error();
            flash(t("passwordCopied"));
        } catch { flash(t("passwordCopyFailed"), true); }
        finally { copyPassword.disabled = false; }
    });
    const actions = document.createElement("div");
    actions.className = "credential-actions";
    actions.append(copyPassword, copyUsername);
    item.append(identity, actions);
    return item;
}

async function runSearch(rawQuery) {
    const query = rawQuery.trim();
    if (!query) { clearSearch(); return; }
    if (selectedMode !== "WEB" || !isAuthenticated || !vaultList.value) return;
    searchPanel.hidden = false;
    credentialsList.hidden = true;
    credentialsStatus.hidden = true;
    searchResults.replaceChildren();
    searchStatus.textContent = t("searchRunning");
    try {
        const result = await request("SEARCH_CREDENTIALS", { vaultId: vaultList.value, query });
        searchResults.replaceChildren();
        if (!result?.ok || result.state !== "READY") {
            searchStatus.textContent = result?.state === "LOCKED" ? t("unlockToSearch") : t("searchFailed");
            if (result?.state === "LOCKED") setVaultStatus("LOCKED");
            return;
        }
        if (!result.entries.length) { searchStatus.textContent = t("searchNoResults"); return; }
        searchStatus.textContent = result.truncated ? t("searchTruncated", String(result.entries.length)) : "";
        for (const credential of result.entries) searchResults.append(searchResultItem(credential));
    } catch { searchStatus.textContent = t("searchFailed"); }
}

async function refreshCredentialMatches() {
    if (!credentialsList || !credentialsStatus) return;
    credentialsList.replaceChildren();
    if (selectedMode !== "WEB" || !isAuthenticated || !vaultList.value) {
        credentialsStatus.textContent = t("signInAndUnlockToSearch");
        return;
    }
    const status = await request("GET_VAULT_STATUS");
    if (!status?.ok || status.vaultStatus !== "UNLOCKED") {
        credentialsStatus.textContent = t("unlockToSearch");
        return;
    }
    credentialsStatus.textContent = t("searchingMatches");
    try {
        const result = await request("LIST_MATCHING_CREDENTIALS", { vaultId: vaultList.value, allowSubdomains: allowSubdomains?.checked === true });
        credentialsList.replaceChildren();
        if (!result?.ok || result.state !== "READY") {
            credentialsStatus.textContent = result?.state === "UNSUPPORTED_PAGE" ? t("httpsOnly")
                : result?.state === "LOCKED" ? t("unlockToSearch") : t("pageCheckFailed");
            return;
        }
        if (websiteHost) websiteHost.textContent = result.pageHost || t("currentHttpsPage");
        if (!result.entries.length) {
            credentialsStatus.textContent = t("noMatches");
            return;
        }
        credentialsStatus.textContent = "";   // a lista fala por si; sem contagem redundante
        for (const credential of result.entries) {
            const item = document.createElement("li");
            const identity = document.createElement("div");
            identity.className = "credential-identity";
            const icon = document.createElement("span");
            renderServiceIcon(icon, document, credential.name, credential.credentialHost, { assetBase: new URL("../service-icons/", import.meta.url).href });
            const name = document.createElement("strong");
            name.textContent = credential.name;
            const username = document.createElement("span");
            username.textContent = credential.username || t("noUsername");
            identity.append(icon, name, username);
            let consent = null;
            let consentPanel = null;
            if (credential.requiresSubdomainConsent === true) {
                const scope = document.createElement("p");
                scope.className = "supporting-copy";
                scope.textContent = t("savedForSubdomain", credential.credentialHost);
                consent = document.createElement("input");
                consent.type = "checkbox";
                // O nome acessível começa pelo texto visível («Confirmo o preenchimento em …»; WCAG 2.5.3) e acrescenta a password.
                consent.setAttribute("aria-label", t("confirmFillAria", result.pageHost, credential.name, credential.credentialHost));
                const scopeLabel = document.createElement("label");
                scopeLabel.textContent = t("confirmFill", result.pageHost);
                scopeLabel.prepend(consent);
                scopeLabel.className = "checkbox-label";
                consentPanel = document.createElement("div");
                consentPanel.className = "credential-scope";
                consentPanel.append(scope, scopeLabel);
            }
            const fill = document.createElement("button");
            fill.type = "button";
            fill.className = "button button-primary fill-button";
            fill.textContent = t("fill");
            fill.disabled = consent !== null;
            // Ações secundárias num menu discreto (⋯): copiar utilizador e copiar password.
            const more = document.createElement("button");
            more.type = "button";
            more.className = "icon-button more-button";
            more.setAttribute("aria-haspopup", "menu");
            more.setAttribute("aria-expanded", "false");
            more.setAttribute("aria-label", t("moreActions", credential.name));
            more.title = t("moreActions", credential.name);
            more.append(dotsIcon());
            const menu = document.createElement("div");
            menu.className = "credential-menu";
            menu.setAttribute("role", "menu");
            menu.hidden = true;
            const copyUsername = menuItem(t("copyUsername"), "M4 20a8 8 0 0 1 16 0M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8Z");
            copyUsername.disabled = !credential.username;
            const copyPassword = menuItem(t("copyPassword"), "M7 11V8a5 5 0 0 1 10 0v3M5 11h14v9H5z");
            copyPassword.disabled = consent !== null;
            menu.append(copyUsername, copyPassword);
            const closeMenu = (restoreFocus) => {
                menu.hidden = true;
                more.setAttribute("aria-expanded", "false");
                if (restoreFocus) more.focus();
            };
            more.addEventListener("click", (event) => {
                event.stopPropagation();
                const opening = menu.hidden;
                closeOpenMenus();
                if (!opening) return;
                menu.hidden = false;
                more.setAttribute("aria-expanded", "true");
                menu.querySelector("button:not([disabled])")?.focus();
            });
            menu.addEventListener("keydown", (event) => {
                if (event.key === "Escape") { event.stopPropagation(); closeMenu(true); return; }
                const enabled = [...menu.querySelectorAll("button:not([disabled])")];
                const at = enabled.indexOf(document.activeElement);
                if (event.key === "ArrowDown") { event.preventDefault(); enabled[(at + 1) % enabled.length]?.focus(); }
                if (event.key === "ArrowUp") { event.preventDefault(); enabled[(at - 1 + enabled.length) % enabled.length]?.focus(); }
            });
            item.addEventListener("pv-close-menu", () => closeMenu(false));
            consent?.addEventListener("change", () => { fill.disabled = !consent.checked; copyPassword.disabled = !consent.checked; });
            fill.addEventListener("click", async () => {
                fill.disabled = true;
                fill.setAttribute("aria-busy", "true");
                try {
                    const response = await request("FILL_CREDENTIAL", { vaultId: vaultList.value, entryId: credential.entryId, allowSubdomains: consent?.checked === true });
                    if (response?.state === "FILLED") {
                        flash(response.step === "USERNAME" ? t("filledUsername") : response.step === "PASSWORD" ? t("filledPassword") : t("filled"));
                        flashButton(fill, t("fillDone"));
                    } else {
                        flash(response?.state === "NO_LOGIN_FORM" ? t("noLoginForm")
                            : response?.state === "LOCKED" ? t("vaultLockedUnlockAgain") : t("fillFailed"), true);
                    }
                    if (response?.state === "LOCKED") setVaultStatus("LOCKED");
                } catch { flash(t("fillFailed"), true); }
                finally { fill.removeAttribute("aria-busy"); fill.disabled = consent !== null && consent.checked !== true; }
            });
            copyUsername.addEventListener("click", async () => {
                closeMenu(true);
                try {
                    await navigator.clipboard.writeText(credential.username);
                    flash(t("usernameCopied"));
                } catch { flash(t("usernameCopyFailed"), true); }
            });
            copyPassword.addEventListener("click", async () => {
                closeMenu(true);
                flash(t("authorisingCopy"));
                try {
                    const permission = { permissions: ["clipboardWrite"] };
                    if (!await chrome.permissions.request(permission)) throw new Error();
                    const response = await request("COPY_CREDENTIAL_PASSWORD", { vaultId: vaultList.value, entryId: credential.entryId, allowSubdomains: consent?.checked === true });
                    if (response?.ok !== true || response.state !== "COPIED") throw new Error();
                    flash(t("passwordCopied"));
                } catch { flash(t("passwordCopyFailed"), true); }
            });
            const actions = document.createElement("div");
            actions.className = "credential-actions";
            actions.append(fill, more);
            item.append(identity, actions, menu);
            if (consentPanel) item.append(consentPanel);
            credentialsList.append(item);
        }
    } catch { credentialsStatus.textContent = t("pageCheckFailed"); }
}

function generateLocalPassword() {
    try {
        const value = generatePassword({ length: Number(passwordLength?.value), excludeAmbiguous: excludeAmbiguous?.checked === true });
        generatedPassword.value = value;
        copyPasswordButton.disabled = false;
        generatorStatus.textContent = "";
    } catch {
        generatedPassword.value = "";
        copyPasswordButton.disabled = true;
        generatorStatus.textContent = t("lengthRange");
    }
}

passwordLength?.addEventListener("input", () => {
    if (passwordLengthValue) passwordLengthValue.value = passwordLength.value;
});

async function reflectSignedOutSession() {
    try {
        const status = await request("GET_STATUS");
        if (!status?.ok || status.accountStatus !== "SIGNED_OUT") return false;
        if (Number.isSafeInteger(status.generation)) generation = Math.max(generation, status.generation);
        setAccount("SIGNED_OUT");
        const vault = await request("GET_VAULT_STATUS");
        if (vault?.ok) {
            if (Number.isSafeInteger(vault.generation)) generation = Math.max(generation, vault.generation);
            setVaultStatus("LOCKED");
            lock.hidden = true;
        }
        message.textContent = t("sessionExpired");
        return true;
    } catch { return false; }
}

async function refreshVaults() {
    try {
        const result = await request("LIST_VAULTS");
        if (!result?.ok || !Array.isArray(result.vaults)) throw new Error("VAULT_LIST_FAILED");
        const vaults = result.vaults.filter(vault => typeof vault?.vaultId === "string" && vault.vaultId.length > 0);
        const previous = vaultList.value;
        vaultList.replaceChildren();
        for (const [index, vault] of vaults.entries()) {
            const option = document.createElement("option");
            option.value = vault.vaultId;
            option.textContent = vaults.length === 1 ? t("personalVault") : t("vaultNumber", index + 1);
            vaultList.append(option);
        }
        if (vaults.some(vault => vault.vaultId === previous)) vaultList.value = previous;
        vaultList.hidden = vaultListLabel.hidden = vaults.length < 2;
        vaultSummary.hidden = vaults.length > 1;
        vaultSummary.textContent = vaults.length ? t("personalVault") : t("noVaults");
        vaultCount = vaults.length;
        applyPrepareVisibility();
        prepare.disabled = !isAuthenticated || !vaultList.value;
    } catch (error) {
        vaultList.replaceChildren();
        vaultList.hidden = vaultListLabel.hidden = true;
        vaultSummary.hidden = false;
        vaultSummary.textContent = t("vaultsLoadFailed");
        vaultCount = 0;
        applyPrepareVisibility();
        prepare.disabled = true;
        if (await reflectSignedOutSession()) return;
        throw error;
    }
}

async function refreshStatus() {
    try {
        const mode = await request("GET_VAULT_MODE");
        if (mode?.ok) setMode(mode);
    } catch { /* A falta de resposta conserva o modo Web seguro. */ }
    if (selectedMode !== "WEB") return;
    const result = await request("GET_STATUS");
    if (result?.ok) {
        generation = result.generation;
        setAccount(result.accountStatus);
        const vault = await request("GET_VAULT_STATUS");
        if (vault?.ok) { generation = Math.max(generation, vault.generation); setVaultStatus(vault.vaultStatus); lock.hidden = vault.vaultStatus !== "UNLOCKED"; }
        if (result.accountStatus === "AUTHENTICATED") {
            try { await refreshVaults(); } catch { message.textContent = t("serverUnavailable"); }
            maybePrepareAutomatically();
            if (vault?.vaultStatus === "UNLOCKED") await refreshCredentialMatches();
        }
    }
}

vaultMode?.addEventListener("change", async () => {
    const requested = vaultMode.value;
    try {
        const result = await request("SELECT_VAULT_MODE", { mode: requested });
        if (!result?.ok) throw new Error();
        setMode(result);
        if (selectedMode === "WEB") await refreshStatus();
    } catch {
        vaultMode.value = selectedMode;
        modeMessage.textContent = t("modeUnavailable");
    }
});

login.addEventListener("click", async () => {
    message.textContent = "";
    login.disabled = true;
    let authorizationOperationId = null;
    try {
        const origin = normalizeServerOrigin(CONFIGURED_SERVER_ORIGIN);
        const permission = { origins: [exactOriginPattern(origin)] };
        let prepared = preparedAuthorization;
        if (!prepared || prepared.expiresAt <= Date.now()) {
            if (!await chrome.permissions.contains(permission) && !await chrome.permissions.request(permission)) throw new Error();
            prepared = await prepareAuthorizationIfPermitted();
            if (!prepared) throw new Error();
            preparedAuthorization = prepared;
            message.textContent = t("authorisedPressAgain");
            return;
        }
        preparedAuthorization = null;
        authorizationOperationId = prepared.operationId;
        const authorizationUrl = new URL(prepared.authorizationUrl);
        if (authorizationUrl.origin !== origin || authorizationUrl.pathname !== "/connect/authorize" || authorizationUrl.username || authorizationUrl.password || authorizationUrl.hash) throw new Error();
        const authorizationFlow = chrome.identity.launchWebAuthFlow({ url: authorizationUrl.href, interactive: true });
        const redirectUrl = await authorizationFlow;
        if (typeof redirectUrl !== "string" || !redirectUrl) throw new Error();
        const result = await request("AUTH_COMPLETE", { operationId: authorizationOperationId, redirectUrl });
        if (!result?.ok || result.accountStatus !== "AUTHENTICATED") throw new Error();
        authorizationOperationId = null;
        setAccount("AUTHENTICATED");
        // Mostra um estado seguro enquanto a aplicação consulta o estado real do cofre.
        setVaultStatus("LOCKED");
        manualPrepare = false;
        await refreshVaults();
        const vault = await request("GET_VAULT_STATUS");
        if (vault?.ok) {
            if (Number.isSafeInteger(vault.generation)) generation = Math.max(generation, vault.generation);
            setVaultStatus(vault.vaultStatus);
        }
        maybePrepareAutomatically();
    } catch {
        message.textContent = t("signInFailed");
    } finally {
        if (authorizationOperationId) void request("AUTH_CANCEL", { operationId: authorizationOperationId });
        login.disabled = false;
    }
});

logout.addEventListener("click", async () => {
    selectionEpoch++;
    prepared = null;
    unlocking = null;
    manualPrepare = false;
    const result = await request("AUTH_LOGOUT", { generation });
    unlockForm.hidden = true;
    clearPassword();
    credentialsList?.replaceChildren();
    setVaultStatus("LOCKED");
    setAccount("SIGNED_OUT");
    if (!result?.ok) message.textContent = t("signedOutLocally");
    await refreshStatus();
});

vaultList.addEventListener("change", () => {
    const epoch = ++selectionEpoch;
    prepared = null;
    unlocking = null;
    void request("LOCK", { generation }).then(result => {
        if (epoch === selectionEpoch && result?.ok && Number.isSafeInteger(result.generation)) generation = result.generation;
    }).catch(() => {});
    setVaultStatus("LOCKED");
    lock.hidden = true;
    prepared = null;
    unlockForm.hidden = true;
    clearPassword();
    prepare.disabled = !vaultList.value;
});

// Pede ao servidor o cabeçalho do cofre antes de a password ser escrita (o worker não faz outro pedido de rede com ela).
// Com um só cofre o campo aparece logo (desativado até estar preparado), sem o passo extra.
function startPreparation({ keepMessage = false } = {}) {
    if (preparation?.epoch === selectionEpoch) return preparation.promise;
    const epoch = selectionEpoch;
    const vaultId = vaultList.value;
    const merged = vaultCount === 1;
    if (!keepMessage) message.textContent = "";
    prepared = null;
    preparedExpiresAt = null;
    clearPassword();
    if (merged) {
        manualPrepare = false;
        applyPrepareVisibility();
        unlockForm.hidden = false;
        setUnlockControls(false);
    } else {
        unlockForm.hidden = true;
        prepare.disabled = true;
    }
    setBusy(t("preparingUnlock"));
    const current = { epoch };
    current.promise = (async () => {
        try {
            const result = await request("PREPARE_VAULT_UNLOCK", { vaultId });
            if (epoch !== selectionEpoch || vaultId !== vaultList.value) return;
            if (!result?.ok || result.type !== "VAULT_PREPARED") throw new Error();
            prepared = { operationId: result.operationId, generation: result.generation };
            preparedExpiresAt = Number.isSafeInteger(result.expiresAt) ? result.expiresAt : null;
            generation = result.generation;
            unlockForm.hidden = false;
            setUnlockControls(true);
            passwordInput.focus();
            // Num popup de 600 px o botão «Desbloquear» pode ficar abaixo da dobra da vista: traz-o para a vista (sem animação).
            unlockButton?.scrollIntoView?.({ block: "nearest", behavior: "instant" });
        } catch {
            if (epoch !== selectionEpoch || vaultId !== vaultList.value) return;
            unlockForm.hidden = true;
            if (await reflectSignedOutSession()) return;
            message.textContent = t("prepareFailed");
            manualPrepare = true;
            applyPrepareVisibility();
            prepare.disabled = false;
        } finally {
            if (preparation === current) preparation = null;
            if (vaultState !== "UNLOCKING") setBusy(null);
        }
    })();
    preparation = current;
    return current.promise;
}

function maybePrepareAutomatically({ keepMessage = false } = {}) {
    if (vaultCount !== 1 || manualPrepare || !isAuthenticated || vaultState !== "LOCKED" || !vaultList.value) return;
    if (prepared || unlocking || preparation?.epoch === selectionEpoch) return;
    void startPreparation({ keepMessage });
}

prepare.addEventListener("click", () => startPreparation());

unlockForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (!prepared) return;
    let password = passwordInput.value;
    clearPassword();
    const operation = prepared;
    const expiresAt = preparedExpiresAt;
    const epoch = selectionEpoch;
    prepared = null;
    preparedExpiresAt = null;
    if (expiresAt !== null && expiresAt <= Date.now()) {
        // A operação já caducou no worker: não se envia a password; o botão volta para preparar de novo.
        password = "";
        void request("CANCEL_PREPARED_UNLOCK", operation).catch(() => {});
        unlockForm.hidden = true;
        manualPrepare = true;
        applyPrepareVisibility();
        prepare.disabled = !isAuthenticated || !vaultList.value;
        message.textContent = t("prepareExpired");
        return;
    }
    unlocking = operation;
    setVaultStatus("UNLOCKING");
    setUnlockControls(false);
    let failed = false;
    try {
        const pending = request("VAULT_UNLOCK", { ...operation, password });
        password = "";
        const result = await pending;
        if (epoch !== selectionEpoch) return;
        if (!result?.ok || result.type !== "VAULT_UNLOCKED") throw new Error();
        unlocking = null;
        setVaultStatus("UNLOCKED");
        lock.hidden = false;
        await refreshCredentialMatches();
    } catch {
        if (epoch !== selectionEpoch) return;
        failed = true;
        unlocking = null;
        setVaultStatus("LOCKED");
        prepare.disabled = !isAuthenticated || !vaultList.value;
        message.textContent = t("unlockFailed");
    } finally {
        setUnlockControls(true);
        if (epoch === selectionEpoch) unlockForm.hidden = true;
        // Com um só cofre a tentativa seguinte já vem preparada (a mensagem de erro mantém-se).
        if (failed) maybePrepareAutomatically({ keepMessage: true });
    }
});

document.querySelector("#cancel").addEventListener("click", async () => {
    const operation = prepared ?? unlocking;
    const epoch = ++selectionEpoch;
    prepared = null;
    preparedExpiresAt = null;
    unlocking = null;
    manualPrepare = true;
    applyPrepareVisibility();
    setVaultStatus("LOCKED");
    clearPassword();
    unlockForm.hidden = true;
    prepare.disabled = true;
    try {
        if (operation) {
            const result = await request("CANCEL_PREPARED_UNLOCK", operation);
            if (epoch === selectionEpoch && result?.ok && Number.isSafeInteger(result.generation)) generation = result.generation;
        }
    } catch {
        if (epoch === selectionEpoch) message.textContent = t("cancelUnconfirmed");
    } finally {
        if (epoch === selectionEpoch) prepare.disabled = !isAuthenticated || !vaultList.value;
    }
});

lock.addEventListener("click", async () => {
    const epoch = ++selectionEpoch;
    prepared = null;
    preparedExpiresAt = null;
    unlocking = null;
    manualPrepare = true;
    applyPrepareVisibility();
    setVaultStatus("LOCKED");
    lock.hidden = true;
    unlockForm.hidden = true;
    clearPassword();
    await request("LOCK", { generation });
    if (epoch !== selectionEpoch) return;
    generation++;
    prepared = null;
    unlockForm.hidden = true;
    clearPassword();
    setVaultStatus("LOCKED");
    lock.hidden = true;
    prepare.disabled = !isAuthenticated || !vaultList.value;
});

document.querySelector("#refresh-credentials")?.addEventListener("click", () => { clearSearch(); void refreshCredentialMatches(); });
searchForm?.addEventListener("submit", event => { event.preventDefault(); void runSearch(searchInput.value); });
searchClear?.addEventListener("click", () => { clearSearch(); searchInput?.focus(); });
searchInput?.addEventListener("keydown", event => { if (event.key === "Escape" && searchInput.value) { event.stopPropagation(); clearSearch(); } });
allowSubdomains?.addEventListener("change", () => void refreshCredentialMatches());
generatePasswordButton?.addEventListener("click", generateLocalPassword);
// A password já aparece criada ao abrir o gerador e acompanha as opções, sem carregar em «Gerar».
passwordLength?.addEventListener("input", generateLocalPassword);
excludeAmbiguous?.addEventListener("change", generateLocalPassword);
generateLocalPassword();
copyPasswordButton?.addEventListener("click", async () => {
    if (!generatedPassword?.value) return;
    try {
        if (!await chrome.permissions.request({ permissions: ["clipboardWrite"] })) {
            generatorStatus.textContent = t("clipboardPermissionDenied");
            return;
        }
        await navigator.clipboard.writeText(generatedPassword.value);
        generatorStatus.textContent = t("generatedCopied");
    } catch { generatorStatus.textContent = t("copyManually"); }
});

const savePromptSettings = createSavePromptSettings({
    checkbox: document.querySelector("#save-prompt-enabled"), message: document.querySelector("#save-prompt-message"),
    neverList: document.querySelector("#save-prompt-never"), request, permissions: chrome.permissions, document,
    keepsPermission: async () => (await request("INLINE_ICON_SETTINGS")).enabled === true
});
const inlineIconSettings = createInlineIconSettings({
    checkbox: document.querySelector("#inline-icon-enabled"), message: document.querySelector("#inline-icon-message"), request, permissions: chrome.permissions,
    keepsPermission: async () => (await request("SAVE_PROMPT_SETTINGS")).enabled === true
});
void savePromptSettings.refresh();
void inlineIconSettings.refresh();
void refreshStatus();
setActiveView("credentials");
