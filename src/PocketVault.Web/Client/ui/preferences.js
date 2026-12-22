// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Preferências deste browser para o cofre: tema, animações, tempo de bloqueio e limpeza da área de transferência.
// Não são dados do cofre. O tempo de bloqueio só pode ser mais curto do que o de origem, nunca mais longo.
import { t } from "../i18n/i18n.js";

export const PREFERENCES = Object.freeze({
    theme: { label: "Tema", fallback: "system", options: [["system", "Igual ao sistema"], ["light", "Claro"], ["dark", "Escuro"]] },
    motion: { label: "Animações", fallback: "system", options: [["system", "Igual ao sistema"], ["reduced", "Reduzidas"]] },
    lockMinutes: { label: "Bloquear depois de inatividade", fallback: "15", options: [["1", "1 minuto"], ["5", "5 minutos"], ["10", "10 minutos"], ["15", "15 minutos"]] },
    clipboardSeconds: {
        label: "Limpar a área de transferência", fallback: "0",
        options: [["0", "Não limpar"], ["30", "Passados 30 segundos"], ["60", "Passado 1 minuto"]],
        help: "O browser pede permissão para ler a área de transferência: só é apagada se ainda lá estiver o que copiaste."
    }
});

const PREFIX = "pocketvault.pref.";

export function createPreferences({ storage, doc, media = null }) {
    const memory = new Map();
    const get = name => {
        let value = memory.get(name);
        if (value === undefined) { try { value = storage?.getItem(PREFIX + name); } catch { /* sem armazenamento */ } }
        return PREFERENCES[name].options.some(([option]) => option === value) ? value : PREFERENCES[name].fallback;
    };

    // O atributo vai no <html>: os diálogos são acrescentados ao body e têm de seguir o mesmo tema.
    function apply() {
        const theme = get("theme");
        doc.documentElement.setAttribute("data-theme", theme === "system" ? (media?.matches ? "light" : "dark") : theme);
        if (get("motion") === "reduced") doc.documentElement.setAttribute("data-motion", "reduced");
        else doc.documentElement.removeAttribute("data-motion");
    }

    function set(name, value) {
        memory.set(name, value);
        try { storage?.setItem(PREFIX + name, value); } catch { /* dura até recarregar */ }
        apply();
    }

    media?.addEventListener?.("change", apply);

    /// Desenha as escolhas dentro de `host`. Gravam logo, com «Guardado» ao lado.
    function mount(host) {
        const rows = Object.entries(PREFERENCES).map(([name, preference]) => {
            const row = doc.createElement("div");
            row.className = "pv-pref";
            const label = doc.createElement("label");
            label.htmlFor = `pv-pref-${name}`;
            label.textContent = t(preference.label);
            const select = doc.createElement("select");
            select.id = `pv-pref-${name}`;
            select.append(...preference.options.map(([value, text]) => {
                const option = doc.createElement("option");
                option.value = value;
                option.textContent = t(text);
                return option;
            }));
            select.value = get(name);
            const saved = doc.createElement("span");
            saved.className = "pv-pref__saved";
            saved.setAttribute("role", "status");
            select.addEventListener("change", () => { set(name, select.value); saved.textContent = t("Guardado"); });
            row.append(label, select, saved);
            if (preference.help) {
                const help = doc.createElement("p");
                help.className = "pv-pref__help";
                help.textContent = t(preference.help);
                row.append(help);
            }
            return row;
        });
        host.append(...rows);
    }

    return Object.freeze({
        apply, set, get, mount,
        idleMs: () => Number(get("lockMinutes")) * 60_000,
        clipboardMs: () => Number(get("clipboardSeconds")) * 1000
    });
}

/// Apaga o que o cofre copiou, passado o tempo escolhido ou ao bloquear, e só se a área de transferência ainda o tiver:
/// sem permissão de leitura não se apaga o que possa ter outra origem. O valor só fica em memória até lá.
export function createClipboardCleaner({ clipboard, delayMs, schedule = setTimeout, cancel = clearTimeout }) {
    let pending = null;
    let timer = null;

    async function flush() {
        const value = pending;
        pending = null;
        if (timer !== null) { cancel(timer); timer = null; }
        if (value === null) return;
        try { if (await clipboard.readText() === value) await clipboard.writeText(""); } catch { /* sem permissão: fica como está */ }
    }

    function track(value) {
        if (timer !== null) { cancel(timer); timer = null; }
        pending = null;
        const delay = delayMs();
        if (delay <= 0 || typeof clipboard?.readText !== "function") return;
        pending = value;
        timer = schedule(() => { timer = null; void flush(); }, delay);
    }

    return Object.freeze({ track, flush });
}
