// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { INLINE_ICON_ORIGINS } from "../inline/origins.js";
import { t } from "../i18n/i18n.js";

// Definição «Mostrar o ícone nos campos de login» (ADR-0107): desligada por omissão; ligar pede a permissão
// opcional de host no gesto do utilizador (recusar deixa tudo como está) e regista o content script no worker.
// Não trata passwords; só estado. A permissão de host é partilhada com o pedido «Guardar password?»: só é
// devolvida ao browser quando a outra funcionalidade também não a usa (`keepsPermission`).
const MESSAGES = Object.freeze({
    get unavailable() { return t("inlineSettingsUnavailable"); },
    get off() { return t("inlineSettingsOff"); },
    get on() { return t("inlineSettingsOn"); },
    get denied() { return t("inlineSettingsDenied"); },
    get failed() { return t("inlineSettingsFailed"); }
});

export function createInlineIconSettings({ checkbox, message, request, permissions, keepsPermission = async () => false }) {
    if (!checkbox || !message) return Object.freeze({ refresh: async () => {} });
    let busy = false;

    async function releasePermission() {
        if (await keepsPermission().catch(() => true)) return;
        await permissions.remove({ origins: [...INLINE_ICON_ORIGINS] }).catch(() => {});
    }
    function render(settings) {
        const available = settings?.ok === true && settings.available === true;
        checkbox.checked = available && settings.enabled === true;
        checkbox.disabled = !available;
        message.textContent = !available ? MESSAGES.unavailable : checkbox.checked ? MESSAGES.on : MESSAGES.off;
    }
    async function refresh() {
        render(await request("INLINE_ICON_SETTINGS").catch(() => null));
    }

    checkbox.addEventListener("change", async () => {
        if (busy) return;
        busy = true;
        const wanted = checkbox.checked;
        checkbox.disabled = true;
        try {
            if (wanted) {
                // O pedido de permissão tem de ser a primeira operação assíncrona do gesto.
                if (!(await permissions.request({ origins: [...INLINE_ICON_ORIGINS] }))) { checkbox.checked = false; message.textContent = MESSAGES.denied; return; }
                const result = await request("INLINE_ICON_SET_ENABLED", { enabled: true });
                if (result?.ok !== true || result.state !== "ENABLED") {
                    checkbox.checked = false;
                    await releasePermission();
                    message.textContent = result?.state === "UNAVAILABLE" ? MESSAGES.unavailable : MESSAGES.failed;
                    return;
                }
                message.textContent = MESSAGES.on;
            } else {
                const result = await request("INLINE_ICON_SET_ENABLED", { enabled: false });
                if (result?.ok !== true) { checkbox.checked = true; message.textContent = MESSAGES.failed; return; }
                await releasePermission();
                message.textContent = MESSAGES.off;
            }
        } catch {
            checkbox.checked = !wanted;
            message.textContent = MESSAGES.failed;
        } finally {
            busy = false;
            checkbox.disabled = INLINE_ICON_ORIGINS.length === 0;
        }
    });

    return Object.freeze({ refresh });
}
