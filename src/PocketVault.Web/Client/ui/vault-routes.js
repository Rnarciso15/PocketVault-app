// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Endereço de cada vista do cofre: só o nome da vista no fragmento, nunca dados do cofre.
const LISTS = Object.freeze({ passwords: "entries", favoritos: "favorites", pastas: "folders", notas: "notes", documentos: "documents" });
export const SETTINGS_TABS = Object.freeze({ seguranca: "security", sessoes: "sessions", geral: "general" });

/// Devolve { nav } para uma lista, { panel, tab } para Perfil ou Definições, ou null se o fragmento não for uma vista.
export function parseRoute(hash) {
    const [view, tab, ...rest] = String(hash ?? "").replace(/^#/, "").split("/");
    if (rest.length) return null;
    if (view === "definicoes") {
        if (tab === undefined) return { panel: "settings", tab: "security" };
        return Object.hasOwn(SETTINGS_TABS, tab) ? { panel: "settings", tab: SETTINGS_TABS[tab] } : null;
    }
    if (tab !== undefined) return null;
    if (view === "gerador") return { panel: "generator", tab: "generator" };
    if (view === "importar") return { panel: "transfer", tab: "transfer" };
    if (view === "perfil") return { panel: "profile", tab: "profile" };
    return Object.hasOwn(LISTS, view) ? { nav: LISTS[view] } : null;
}

export function formatRoute({ nav, panel, tab }) {
    if (panel === "profile") return "#perfil";
    if (panel === "generator") return "#gerador";
    if (panel === "transfer") return "#importar";
    if (panel === "settings") {
        const name = Object.keys(SETTINGS_TABS).find(key => SETTINGS_TABS[key] === tab);
        return name && name !== "seguranca" ? `#definicoes/${name}` : "#definicoes";
    }
    const name = Object.keys(LISTS).find(key => LISTS[key] === nav);
    return name ? `#${name}` : "";
}
