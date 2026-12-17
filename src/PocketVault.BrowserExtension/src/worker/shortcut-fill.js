// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { t } from "../i18n/i18n.js";

// Atalho de teclado «preencher» (ADR-0109): a invocação do comando é o gesto do utilizador (concede activeTab ao separador
// ativo) e a sua confirmação. Reutiliza o serviço de preenchimento — mesma correspondência exata do site (sem subdomínios),
// mesma verificação do separador, mesma entrega mínima de campos. Com várias contas nunca escolhe: abre o popup.
// O feedback vai para o distintivo e o título do botão da extensão (sem tocar na página).
export const SHORTCUT_COMMAND = "fill-login";
const FEEDBACK_MS = 3500;
const COLORS = Object.freeze({ ok: "#1f7a3d", info: "#1768c9", warn: "#9a5b00", error: "#b3261e" });

export function createShortcutFill({ getContext, autofill, action, openPopup, setTimer = setTimeout }) {
    let running = false;
    let clearTimerId = null;

    async function show(text, color, title) {
        try {
            await action.setBadgeText({ text });
            await action.setBadgeBackgroundColor({ color });
            await action.setTitle({ title });
        } catch { /* Sem feedback visual o preenchimento continua válido. */ }
        if (clearTimerId !== null) clearTimerId = null;
        clearTimerId = setTimer(() => {
            clearTimerId = null;
            void Promise.resolve().then(() => action.setBadgeText({ text: "" })).then(() => action.setTitle({ title: t("actionTitle") })).catch(() => {});
        }, FEEDBACK_MS);
    }

    async function run() {
        if (running) return "BUSY";
        running = true;
        try {
            const context = await getContext();
            if (!context?.authenticated) { await show("!", COLORS.warn, t("shortcutSignedOut")); return "SIGNED_OUT"; }
            if (!context.unlocked) { await show("!", COLORS.warn, t("shortcutLocked")); return "LOCKED"; }
            if (typeof context.vaultId !== "string" || !context.vaultId) { await show("×", COLORS.error, t("shortcutFailed")); return "FAILED"; }
            const matches = await autofill.listMatchingCredentials(context.vaultId, false);
            if (matches?.state === "LOCKED") { await show("!", COLORS.warn, t("shortcutLocked")); return "LOCKED"; }
            if (matches?.state === "UNSUPPORTED_PAGE") { await show("×", COLORS.error, t("shortcutUnsupported")); return "UNSUPPORTED"; }
            if (matches?.state !== "READY" || !Array.isArray(matches.entries)) { await show("×", COLORS.error, t("shortcutFailed")); return "FAILED"; }
            if (matches.entries.length === 0) { await show("0", COLORS.info, matches.pageHost ? t("shortcutNoMatch", matches.pageHost) : t("shortcutNoMatchNoHost")); return "NO_MATCH"; }
            if (matches.entries.length > 1) {
                try { await openPopup(); }
                catch { await show(String(Math.min(matches.entries.length, 99)), COLORS.info, t("shortcutMultiple")); }
                return "MULTIPLE";
            }
            const result = await autofill.fillCredential(context.vaultId, matches.entries[0].entryId, false);
            if (result?.state === "FILLED") { await show("✓", COLORS.ok, t("shortcutFilled")); return "FILLED"; }
            if (result?.state === "NO_LOGIN_FORM") { await show("×", COLORS.error, t("shortcutNoForm")); return "NO_FORM"; }
            if (result?.state === "LOCKED") { await show("!", COLORS.warn, t("shortcutLocked")); return "LOCKED"; }
            await show("×", COLORS.error, t("shortcutFailed"));
            return "FAILED";
        } catch {
            await show("×", COLORS.error, t("shortcutFailed"));
            return "FAILED";
        } finally { running = false; }
    }

    return Object.freeze({ run });
}
