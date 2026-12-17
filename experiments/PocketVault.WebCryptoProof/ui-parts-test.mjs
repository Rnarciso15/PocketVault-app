// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { findMatch, matchesAny, normalizeTerm, rank } from "../../src/PocketVault.Web/Client/ui/search.js";
import { ICON_NAMES, createIcon, hydrateIcons } from "../../src/PocketVault.Web/Client/ui/icons.js";
import { createEmptyState, createTile, splitForHighlight } from "../../src/PocketVault.Web/Client/ui/tiles.js";

// A document with just what these modules use.
class Node {
    constructor(name) { this.name = name; this.attributes = new Map(); this.children = []; this.className = ""; this.textContent = ""; this.type = ""; }
    setAttribute(key, value) { this.attributes.set(key, String(value)); }
    getAttribute(key) { return this.attributes.get(key) ?? null; }
    append(...nodes) { this.children.push(...nodes); }
    replaceChildren(...nodes) { this.children = nodes; }
    get text() { return this.textContent + this.children.map(child => child.text ?? child.data ?? "").join(""); }
}
const doc = {
    createElement: name => new Node(name),
    createElementNS: (_, name) => new Node(name),
    createTextNode: data => ({ data })
};

// --- search
{
    assert.equal(normalizeTerm("  GitHub "), "github");
    assert.equal(normalizeTerm(42), "");
    assert.equal(matchesAny(["Atlas", "atlas@example.test"], ""), true, "no term matches everything");
    assert.equal(matchesAny(["Atlas", undefined, null, 5], "atl"), true);
    assert.equal(matchesAny(["Atlas"], "zzz"), false);

    assert.deepEqual(findMatch("GitHub", "hub"), [3, 6]);
    assert.equal(findMatch("GitHub", "xyz"), null);
    assert.equal(findMatch("GitHub", ""), null, "an empty term marks nothing");
    assert.deepEqual(findMatch("İstanbul", "stan"), [1, 5], "a letter that changes length when folded still maps to the right characters of the text as written");
    assert.deepEqual(findMatch("Café", "cafe"), [0, 4], "accents do not matter when searching");

    const entries = [
        { name: "Atlas", user: "root@example.test", tags: ["work"] },
        { name: "Banco Atlas", user: "b@example.test", tags: [] },
        { name: "Correio", user: "atlas@example.test", tags: [] },
        { name: "Domínio", user: "d@example.test", tags: ["atlas"] },
        { name: "Estúdio", user: "e@example.test", tags: [] }
    ];
    const options = { primary: entry => entry.name, secondary: entry => [entry.user, ...entry.tags] };
    assert.deepEqual(rank(entries, "atlas", options).map(entry => entry.name), ["Atlas", "Banco Atlas", "Correio", "Domínio"], "starts-with, then contains, then other fields, each in input order");
    assert.deepEqual(rank(entries, "", options).map(entry => entry.name), entries.map(entry => entry.name), "no term keeps everything, in order");
    assert.deepEqual(rank(entries, "zzz", options), [], "nothing found is an empty list");
    assert.notEqual(rank(entries, "", options), entries, "a copy, so the caller's list is never reordered");
}

// --- icons
{
    for (const name of ["lock", "grid", "star", "folder", "note", "copy", "eye", "eye-off", "external", "search", "close", "back", "account", "user", "plus", "trash", "dice", "pencil"]) {
        assert.ok(ICON_NAMES.includes(name), `${name} is drawn`);
        const icon = createIcon(doc, name);
        assert.equal(icon.getAttribute("viewBox"), "0 0 24 24");
        assert.equal(icon.getAttribute("aria-hidden"), "true", "an icon is decoration: the button around it has the name");
        assert.ok(icon.children.length >= 1 && icon.children.every(path => /^[MmLlHhVvCcSsQqTtAaZz0-9 .,-]+$/.test(path.getAttribute("d"))), `${name} has plain path data`);
        assert.equal(icon.attributes.has("style"), false, "no inline style: the CSP would refuse it");
    }
    assert.equal(createIcon(doc, "not-an-icon"), null, "an unknown name is nothing, never a guess");

    const holders = [new Node("span"), new Node("span"), new Node("span")];
    holders[0].setAttribute("data-pv-icon", "lock");
    holders[1].setAttribute("data-pv-icon", "not-an-icon");
    holders[2].setAttribute("data-pv-icon", "star");
    hydrateIcons({ querySelectorAll: () => holders }, doc);
    assert.equal(holders[0].children.length, 1, "a placeholder receives its icon");
    assert.equal(holders[1].children.length, 0, "an unknown one is left empty");
    assert.equal(holders[2].children[0].getAttribute("class"), "pv-icon");
}

// --- tiles
{
    assert.deepEqual(splitForHighlight("Atlas Workspace", "work"), [{ text: "Atlas ", hit: false }, { text: "Work", hit: true }, { text: "space", hit: false }]);
    assert.deepEqual(splitForHighlight("Atlas", "atl"), [{ text: "Atl", hit: true }, { text: "as", hit: false }], "a match at the start has no empty part before it");
    assert.deepEqual(splitForHighlight("Atlas", ""), [{ text: "Atlas", hit: false }]);
    assert.deepEqual(splitForHighlight(undefined, "x"), [{ text: "", hit: false }]);

    const entry = createTile(doc, { kind: "entry", title: "Atlas Workspace", subtitle: "atlas@example.test", selected: true, favorite: true, term: "work", key: "k1" });
    assert.equal(entry.name, "button");
    assert.equal(entry.type, "button");
    assert.equal(entry.getAttribute("role"), "option");
    assert.equal(entry.getAttribute("aria-selected"), "true");
    assert.equal(entry.getAttribute("data-kind"), "entry");
    assert.equal(entry.getAttribute("data-key"), "k1");
    const [avatar, text, star] = entry.children;
    assert.equal(avatar.textContent, "A");
    assert.match(avatar.className, /^pv-avatar pv-service-avatar pv-service-fallback-(?:[0-9]|1[01])$/);
    assert.equal(text.children[0].text, "Atlas Workspace");
    assert.ok(text.children[0].children.some(part => part.name === "mark" && part.textContent === "Work" && part.className === "pv-hit"), "the match is marked");
    assert.equal(text.children[1].text, "atlas@example.test");
    assert.equal(star.getAttribute("aria-label"), "Favorito");

    const plain = createTile(doc, { kind: "entry", title: "Banco", subtitle: "" });
    assert.equal(plain.getAttribute("aria-selected"), "false");
    assert.equal(plain.children.length, 2, "no star unless it is a favourite");
    assert.equal(plain.attributes.has("data-key"), false);

    const folder = createTile(doc, { kind: "folder", title: "Trabalho", subtitle: "3 entradas" });
    assert.equal(folder.children[0].className, "pv-avatar pv-avatar--symbol", "a folder has an icon, not a letter");
    assert.equal(folder.children[0].children[0].getAttribute("class"), "pv-icon");
    const note = createTile(doc, { kind: "note", title: "Cartão", subtitle: "Casa" });
    assert.equal(note.children[0].className, "pv-avatar pv-avatar--symbol");
    const document_ = createTile(doc, { kind: "document", title: "Contrato.pdf", subtitle: "application/pdf" });
    assert.equal(document_.children[0].className, "pv-avatar pv-avatar--symbol", "a document has an icon, not a letter");
    assert.equal(document_.getAttribute("data-kind"), "document");

    // What goes into a tile is text: markup in a name is shown, never parsed.
    const hostile = createTile(doc, { kind: "entry", title: "<img src=x onerror=alert(1)>", subtitle: "<b>x</b>" });
    assert.equal(hostile.children[1].children[0].text, "<img src=x onerror=alert(1)>");
    assert.equal(hostile.children[1].children[0].children.every(child => child.name !== "img"), true, "no element is made from a name");

    const empty = createEmptyState(doc, { title: "Sem resultados", message: "Nenhuma entrada corresponde à pesquisa." });
    assert.equal(empty.className, "pv-empty");
    assert.equal(empty.children[0].textContent, "Sem resultados");
    assert.equal(empty.children[1].textContent, "Nenhuma entrada corresponde à pesquisa.");
}

console.log("UI parts tests passed.");

{
 const tile = createTile(doc, { kind: "entry", title: "Conta fictícia", category: "<b>Trabalho</b>", favorite: true });
 assert.equal(tile.children[2].className, "pv-tile__category");
 assert.equal(tile.children[2].textContent, "<b>Trabalho</b>", "a pasta é texto, nunca HTML");
 assert.equal(tile.children[3].className, "pv-tile__star", "a pasta não ocupa o lugar do favorito");
}
