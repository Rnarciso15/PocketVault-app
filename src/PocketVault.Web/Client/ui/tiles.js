// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// The vault's tiles: what one entry, folder or note looks like in the grid. Built with DOM calls from plain
// values the page hands over; it reads nothing, and never sees a password (an entry tile has a name and one line).
import { renderServiceIcon } from "../../../../branding/services/service-icon.js";
import { createIcon } from "./icons.js";
import { findMatch } from "./search.js";

/// The text as up to three parts, the middle one being the search match, so the tile can mark what was found.
export function splitForHighlight(text, term) {
    const value = typeof text === "string" ? text : "";
    const found = findMatch(value, term);
    if (found === null) return [{ text: value, hit: false }];
    const [start, end] = found;
    return [
        { text: value.slice(0, start), hit: false },
        { text: value.slice(start, end), hit: true },
        { text: value.slice(end), hit: false }
    ].filter(part => part.text.length > 0);
}

function fill(doc, element, text, term) {
    element.replaceChildren(...splitForHighlight(text, term).map(part => {
        if (!part.hit) return doc.createTextNode(part.text);
        const mark = doc.createElement("mark");
        mark.className = "pv-hit";
        mark.textContent = part.text;
        return mark;
    }));
}

/// kind: "entry" | "folder" | "note" | "document". Entries get a letter on a hue that follows the title;
/// folders, notes and documents have a fixed icon instead, since none of them is a service.
export function createTile(doc, { kind, title, website = null, subtitle = "", category = null, selected = false, favorite = false, term = "", key = null, actions = [] }) {
    const tile = doc.createElement("button");
    tile.type = "button";
    tile.className = "pv-tile";
    tile.setAttribute("role", "option");
    tile.setAttribute("aria-selected", selected ? "true" : "false");
    tile.setAttribute("data-kind", kind);
    if (key !== null) tile.setAttribute("data-key", key);

    const avatar = doc.createElement("span");
    avatar.setAttribute("aria-hidden", "true");
    if (kind === "entry") {
        renderServiceIcon(avatar, doc, title, website);
    } else {
        avatar.className = "pv-avatar pv-avatar--symbol";
        avatar.append(createIcon(doc, kind === "folder" ? "folder" : kind === "document" ? "document" : "note"));
    }

    const text = doc.createElement("span");
    text.className = "pv-tile__text";
    const name = doc.createElement("strong");
    name.className = "pv-tile__title";
    fill(doc, name, title, term);
    const meta = doc.createElement("span");
    meta.className = "pv-tile__meta";
    fill(doc, meta, subtitle, term);
    text.append(name, meta);

    tile.append(avatar, text);
    if (category !== null) {
        const folder = doc.createElement("span");
        folder.className = "pv-tile__category";
        folder.textContent = category || "Sem pasta";
        tile.append(folder);
    }
    if (favorite) {
        const star = doc.createElement("span");
        star.className = "pv-tile__star";
        star.setAttribute("role", "img");
        star.setAttribute("aria-label", "Favorito");
        star.append(createIcon(doc, "star"));
        tile.append(star);
    }
    if (actions.length > 0) {
        // Atalhos de rato na linha. Não são controlos focáveis (um botão não pode conter botões): por teclado, as mesmas
        // ações estão no detalhe (Enter e depois Ctrl + C / Ctrl + B).
        const bar = doc.createElement("span");
        bar.className = "pv-tile__actions";
        bar.setAttribute("aria-hidden", "true");
        bar.append(...actions.map(({ name, icon, label }) => {
            const action = doc.createElement("span");
            action.className = "pv-tile__action";
            action.setAttribute("data-tile-action", name);
            action.setAttribute("title", label);
            action.append(createIcon(doc, icon));
            return action;
        }));
        tile.append(bar);
    }
    return tile;
}

/// An empty state that invites rather than apologises: a title that names the space and one line under it.
export function createEmptyState(doc, { title, message, actions = [] }) {
    const state = doc.createElement("div");
    state.className = "pv-empty";
    const heading = doc.createElement("strong");
    heading.textContent = title;
    const body = doc.createElement("p");
    body.textContent = message;
    state.append(heading, body);
    if (actions.length > 0) {
        const row = doc.createElement("div");
        row.className = "pv-empty__actions";
        row.append(...actions.map(({ label, onClick }) => {
            const button = doc.createElement("button");
            button.type = "button";
            button.className = "pv-button pv-button--primary";
            button.textContent = label;
            button.addEventListener("click", onClick);
            return button;
        }));
        state.append(row);
    }
    return state;
}
