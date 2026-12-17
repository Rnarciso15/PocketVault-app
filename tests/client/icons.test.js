// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { createIcon, ICON_NAMES } from "../../src/PocketVault.Web/Client/ui/icons.js";

const NEW_ICONS = ["save", "undo", "download", "upload", "replace", "bold", "italic", "heading", "checklist", "quote", "code", "more", "check", "strikethrough", "link", "list-ordered", "rule", "redo"];

function fakeDoc() {
    const element = tag => ({
        tag,
        attributes: {},
        children: [],
        setAttribute(name, value) { this.attributes[name] = value; },
        append(...nodes) { this.children.push(...nodes); }
    });
    return { createElementNS: (_ns, tag) => element(tag) };
}

for (const name of NEW_ICONS) {
    test(`icon "${name}" is registered and renders a hidden 24x24 svg`, () => {
        assert.ok(ICON_NAMES.includes(name));
        const svg = createIcon(fakeDoc(), name);
        assert.equal(svg.attributes["aria-hidden"], "true");
        assert.equal(svg.attributes.viewBox, "0 0 24 24");
        assert.ok(svg.children.length > 0);
        for (const path of svg.children) assert.ok(path.attributes.d.length > 0);
    });
}

test("an unknown icon name yields null", () => {
    assert.equal(createIcon(fakeDoc(), "nao-existe"), null);
});
