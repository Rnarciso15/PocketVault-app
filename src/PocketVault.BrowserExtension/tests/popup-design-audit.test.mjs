// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const popupCss = await readFile(path.join(root, "src/popup/popup.css"), "utf8");
const barCss = await readFile(path.join(root, "src/save-prompt/bar.css"), "utf8");

// Auditoria do design system na extensão (2026-11-17): coerência com o cofre Web por tokens, não por valores soltos.
test("popup e barra usam os tokens de tipografia e de raios, sem valores literais", () => {
    for (const [name, css] of [["popup.css", popupCss], ["bar.css", barCss]]) {
        assert.match(css, /font-family: var\(--pv-font-family-sans\);/, `${name}: família de texto`);
        assert.doesNotMatch(css, /font-family: "?Segoe UI|Arial/, `${name}: família literal`);
        for (const declaration of css.matchAll(/border-radius:\s*([^;]+);/g)) {
            assert.match(declaration[1], /^(?:var\(--pv-radius-[a-z]+\)|50%|999px)$/, `${name}: raio «${declaration[1]}»`);
        }
    }
    assert.match(popupCss, /font-family: var\(--pv-font-family-mono\);/);
});

test("a barra usa o mesmo anel de foco do popup (3 px, token focus-ring)", () => {
    assert.match(barCss, /:focus-visible \{ outline: 3px solid var\(--pv-color-focus-ring\); outline-offset: 2px; \}/);
});

test("alvos pequenos do popup chegam aos 24 px de altura (WCAG 2.5.8)", () => {
    assert.match(popupCss, /\.checkbox-label \{ display: flex; min-height: 24px;/);
});

test("o movimento do popup e da barra só usa tokens --pv-motion-* e respeita prefers-reduced-motion", () => {
    for (const [name, css] of [["popup.css", popupCss], ["bar.css", barCss]]) {
        const stripped = css.replace(/\/\*[\s\S]*?\*\//g, "");
        for (const duration of stripped.matchAll(/(?:transition|animation)[^;{}]*?(\d+(?:\.\d+)?m?s)\b/g)) assert.fail(`${name}: duração literal ${duration[1]}`);
        assert.match(css, /@media \(prefers-reduced-motion: reduce\)/, name);
    }
});
