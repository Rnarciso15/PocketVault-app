// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { SAVE_PROMPT_ORIGINS } from "../save-prompt/origins.js";
import { t } from "../i18n/i18n.js";

// Definições «Guardar passwords»: ativação explícita (permissão opcional de host pedida no gesto do
// utilizador) e lista «Nunca para este site». Não trata passwords; só estado e hosts.
const MESSAGES = Object.freeze({
    get loading() { return t("saveSettingsLoading"); },
    get unavailable() { return t("saveSettingsUnavailable"); },
    get off() { return t("saveSettingsOff"); },
    get on() { return t("saveSettingsOn"); },
    get denied() { return t("saveSettingsDenied"); },
    get failed() { return t("saveSettingsFailed"); }
});

export function createSavePromptSettings({ checkbox, message, neverList, request, permissions, document, keepsPermission = async () => false }) {
    if (!checkbox || !message) return Object.freeze({ refresh: async () => {} });
    let busy = false;

    // A permissão de host é partilhada com o ícone nos campos de login (ADR-0107): não é devolvida enquanto outra a usa.
    async function releasePermission() {
        if (await keepsPermission().catch(() => true)) return;
        await permissions.remove({ origins: [...SAVE_PROMPT_ORIGINS] }).catch(() => {});
    }

    function renderNever(hosts) {
        if (!neverList) return;
        neverList.replaceChildren();
        neverList.hidden = hosts.length === 0;
        for (const host of hosts) {
            const item = document.createElement("li");
            const name = document.createElement("span");
            name.textContent = host;
            const remove = document.createElement("button");
            remove.type = "button";
            remove.className = "text-button";
            remove.textContent = t("askAgain");
            remove.setAttribute("aria-label", t("askAgainFor", host));
            remove.addEventListener("click", async () => {
                remove.disabled = true;
                const result = await request("SAVE_PROMPT_NEVER_REMOVE", { host }).catch(() => null);
                if (result?.ok === true && Array.isArray(result.neverSites)) renderNever(result.neverSites);
                else { remove.disabled = false; message.textContent = MESSAGES.failed; }
            });
            item.append(name, remove);
            neverList.append(item);
        }
    }

    function render(settings) {
        const available = settings?.ok === true && settings.available === true;
        checkbox.checked = available && settings.enabled === true;
        checkbox.disabled = !available;
        message.textContent = !available ? MESSAGES.unavailable : checkbox.checked ? MESSAGES.on : MESSAGES.off;
        renderNever(settings?.ok === true && Array.isArray(settings.neverSites) ? settings.neverSites : []);
    }

    async function refresh() {
        render(await request("SAVE_PROMPT_SETTINGS").catch(() => null));
    }

    checkbox.addEventListener("change", async () => {
        if (busy) return;
        busy = true;
        const wanted = checkbox.checked;
        checkbox.disabled = true;
        try {
            if (wanted) {
                // O pedido de permissão tem de ser a primeira operação assíncrona do gesto.
                if (!(await permissions.request({ origins: [...SAVE_PROMPT_ORIGINS] }))) { checkbox.checked = false; message.textContent = MESSAGES.denied; return; }
                const result = await request("SAVE_PROMPT_SET_ENABLED", { enabled: true });
                if (result?.ok !== true || result.state !== "ENABLED") {
                    checkbox.checked = false;
                    await releasePermission();
                    message.textContent = result?.state === "WRITE_UNAVAILABLE" ? MESSAGES.unavailable : MESSAGES.failed;
                    return;
                }
                message.textContent = MESSAGES.on;
            } else {
                const result = await request("SAVE_PROMPT_SET_ENABLED", { enabled: false });
                if (result?.ok !== true) { checkbox.checked = true; message.textContent = MESSAGES.failed; return; }
                await releasePermission();
                message.textContent = MESSAGES.off;
            }
        } catch {
            checkbox.checked = !wanted;
            message.textContent = MESSAGES.failed;
        } finally {
            busy = false;
            checkbox.disabled = false;
        }
    });

    return Object.freeze({ refresh });
}
