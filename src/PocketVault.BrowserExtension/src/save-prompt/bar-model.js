// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Lógica pura da barra «Guardar password?» (testável sem DOM).
import { t } from "../i18n/i18n.js";

export const MIN_VISIBLE_MS = 600;
export const MIN_DWELL_MS = 400;
const DISMISSIVE = new Set(["NOT_NOW", "CLOSE"]);
// Vida útil do pedido no worker; a barra fecha-se sozinha ao fim deste tempo.
export const SAVE_PROMPT_TTL_MS = 120_000;

// «Atualizar» só substitui a password da entrada existente. Se o utilizador alterou o nome, o utilizador
// ou a pasta, a ação real é criar uma entrada nova com essas edições (nunca sobrescrever a existente).
export function resolveSaveAction(decision, edits, { username, suggestedName }) {
    if (decision !== "UPDATE" || !edits) return decision;
    const sameUser = (edits.username ?? username) === username;
    const name = (edits.name ?? "").trim();
    const sameName = name === "" || name === String(suggestedName ?? "").trim();
    const noFolder = (edits.folder ?? "") === "";
    return sameUser && sameName && noFolder ? "UPDATE" : "SAVE";
}

// Defesa contra clickjacking: só eventos confiáveis, só depois de a barra estar visível sem oclusão
// nem transparência (IntersectionObserver v2, 100% intersetada) durante MIN_VISIBLE_MS seguidos e de o
// ponteiro ou o foco permanecerem dentro da barra durante MIN_DWELL_MS. Mudar a geometria da barra
// repõe os dois temporizadores (uma translação sob o ponteiro não conta como permanência).
export function createActivationGate({ now = () => performance.now(), visibilitySupported }) {
    let visibleSince = null;
    let geometry = null;
    let pointerSince = null;
    let pointerTarget = null;
    let focusSince = null;
    return Object.freeze({
        onVisibility(isVisible, geometryKey = "") {
            if (isVisible !== true) { visibleSince = null; geometry = null; return; }
            if (visibleSince === null) visibleSince = now();
            else if (geometryKey !== geometry) {
                visibleSince = now();
                if (pointerSince !== null) pointerSince = now();
                if (focusSince !== null) focusSince = now();
            }
            geometry = geometryKey;
        },
        // A permanência é do elemento sob o ponteiro: se o alvo muda (barra deslocada por baixo do ponteiro), recomeça.
        onPointer(inside, target = null) {
            if (inside !== true) { pointerSince = null; pointerTarget = null; return; }
            if (pointerSince === null || target !== pointerTarget) { pointerSince = now(); pointerTarget = target; }
        },
        onFocus(inside) { focusSince = inside === true ? (focusSince ?? now()) : null; },
        allows(event, action) {
            if (event?.isTrusted !== true) return false;
            if (DISMISSIVE.has(action)) return true;
            if (visibilitySupported !== true || visibleSince === null || now() - visibleSince < MIN_VISIBLE_MS) return false;
            const since = [pointerSince, focusSince].filter(value => value !== null);
            return since.length > 0 && now() - Math.min(...since) >= MIN_DWELL_MS;
        }
    });
}

// A barra só arranca embutida numa página HTTPS (ou loopback de ensaio), cuja origem o browser indica.
export function isAllowedParentOrigin(value) {
    if (typeof value !== "string") return false;
    try {
        const url = new URL(value);
        return url.origin === value && (url.protocol === "https:" || (url.protocol === "http:" && ["localhost", "127.0.0.1", "[::1]"].includes(url.hostname)));
    } catch { return false; }
}

// Uma só ação principal por contexto (Guardar OU Atualizar); o resto vai para o menu «⋯».
export function describePrompt(view) {
    if (!view || typeof view !== "object" || typeof view.host !== "string" || !view.host) return null;
    const username = typeof view.username === "string" ? view.username : "";
    if (view.state === "LOCKED_NOTICE") {
        return { title: t("barLockedTitle"), description: t("barLockedBody", view.host), primary: "CLOSE", menu: [], actions: ["CLOSE"] };
    }
    if (view.state !== "OFFER") return null;
    if (view.canUpdate === true) {
        const menu = ["NOT_NOW", "SAVE_NEW", "EDIT", "NEVER", "CLOSE_MENU"];
        return { title: t("barUpdateTitle"), description: username ? t("barUpdateBodyUser", view.host, username) : t("barUpdateBody", view.host), primary: "UPDATE", menu, actions: ["UPDATE", ...menu] };
    }
    const menu = ["NOT_NOW", "EDIT", "NEVER", "CLOSE_MENU"];
    return { title: t("barSaveTitle"), description: username ? t("barSaveBodyUser", view.host, username) : t("barSaveBody", view.host), primary: "SAVE", menu, actions: ["SAVE", ...menu] };
}

const RESULT_KEYS = Object.freeze({
    SAVED: "barResultSaved",
    UPDATED: "barResultUpdated",
    WRITE_UNAVAILABLE: "barResultWriteUnavailable",
    NEVER_SAVED: "barResultNeverSaved",
    DISMISSED: "barResultDismissed",
    EXPIRED: "barResultExpired",
    FAILED: "barResultFailed",
    FAILED_RETRY: "barResultFailedRetry"
});

export function resultMessage(state) {
    return t(RESULT_KEYS[state] ?? RESULT_KEYS.FAILED);
}
