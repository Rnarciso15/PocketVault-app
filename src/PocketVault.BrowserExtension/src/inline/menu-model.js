// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Lógica pura do menu do ícone nos campos de login (testável sem DOM). O menu só trata dados de apresentação.
import { t } from "../i18n/i18n.js";

export const MENU_MESSAGE_TYPE = "pocketvault-inline-menu";
export const MENU_TTL_MS = 120_000;
export const MENU_MIN_HEIGHT = 56;
export const MENU_MAX_HEIGHT = 360;
export const SUGGESTED_PASSWORD_LENGTH = 20;
const MAX_ENTRIES = 50;

// O «tipo» do formulário viaja no fragmento do URL do iframe (#login ou #register). Não é um segredo nem uma
// autoridade: a página pode alterá-lo, mas o worker e o content script decidem sozinhos o que aceitam.
export function parseKind(hash) {
    return hash === "#login" ? "login" : hash === "#register" ? "register" : null;
}

// Estados do menu de login a partir das respostas do worker. Falha fechada: tudo o que não é claro é erro.
export function viewForAccount(statusResponse) {
    if (statusResponse?.ok !== true) return { state: "ERROR" };
    return statusResponse.accountStatus === "AUTHENTICATED" ? null : { state: "SIGNED_OUT" };
}
export function viewForVaultStatus(statusResponse) {
    if (statusResponse?.ok !== true) return { state: "ERROR" };
    if (statusResponse.vaultStatus !== "UNLOCKED") return { state: "LOCKED" };
    return null;
}
export function pickVaultId(statusResponse, vaultsResponse) {
    if (typeof statusResponse?.vaultId === "string" && statusResponse.vaultId) return statusResponse.vaultId;
    const vaults = vaultsResponse?.ok === true && Array.isArray(vaultsResponse.vaults) ? vaultsResponse.vaults : [];
    return vaults.length === 1 && typeof vaults[0]?.vaultId === "string" ? vaults[0].vaultId : null;
}
export function viewForCredentials(response) {
    if (response?.ok !== true) return { state: "ERROR" };
    if (response.state === "LOCKED") return { state: "LOCKED" };
    if (response.state !== "READY") return { state: "ERROR" };
    const host = typeof response.pageHost === "string" ? response.pageHost : "";
    const entries = Array.isArray(response.entries) ? response.entries.slice(0, MAX_ENTRIES) : [];
    return entries.length ? { state: "LIST", host, entries } : { state: "NONE", host };
}

export function describeView(view) {
    switch (view.state) {
        case "LOADING": return { title: t("inlineMenuTitle"), body: t("inlineLoading") };
        case "SIGNED_OUT": return { title: t("inlineSignedOutTitle"), body: t("inlineSignedOutBody") };
        case "LOCKED": return { title: t("inlineLockedTitle"), body: t("inlineLockedBody") };
        case "NONE": return { title: t("inlineNoneTitle"), body: view.host ? t("inlineNoneBody", view.host) : t("inlineNoneBodyNoHost") };
        case "LIST": return { title: view.host ? t("inlineListTitle", view.host) : t("inlineMenuTitle"), body: "" };
        case "SUGGEST": return { title: t("inlineGenerateTitle"), body: t("inlineGenerateNotice") };
        default: return { title: t("inlineMenuTitle"), body: t("inlineErrorBody") };
    }
}

const FILL_RESULT_KEYS = Object.freeze({ FILLED: "inlineFilled", LOCKED: "inlineLockedTitle" });
// Etapas de início de sessão: a página de duas etapas recebe o utilizador e depois a password, cada qual pelo menu.
export const PARTIAL_FILL_STEPS = Object.freeze(["USERNAME", "PASSWORD"]);
export function fillResultMessage(state, step) {
    if (state === "FILLED" && step === "USERNAME") return t("inlineFilledUsername");
    if (state === "FILLED" && step === "PASSWORD") return t("inlineFilledPassword");
    return t(FILL_RESULT_KEYS[state] ?? "inlineFillFailed");
}
