// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { loadTokens, resolveTokens } from "../../design-system/tools/lib/tokens.mjs";

const source = path => readFile(new URL(path, import.meta.url), "utf8");

test("o cofre usa os papéis semânticos e os raios compactos do Design System", async () => {
    const css = await source("../../src/PocketVault.Web/wwwroot/tokens.css");
    const { flat, problems } = loadTokens();
    assert.deepEqual(problems, []);
    const resolved = resolveTokens(flat);
    assert.deepEqual(resolved.problems, []);
    const values = resolved.values;
    for (const [web, official, value] of [
        ["bg-app", "color.surface.app.base", "#141518"],
        ["surface-1", "color.surface.app.level-1", "#1d1e22"],
        ["text-primary", "color.text.primary", "#f2f5fa"],
        ["accent-fill", "color.accent.fill", "#1768c9"],
        ["focus-ring", "color.focus.ring", "#9bcaff"],
        ["radius-control", "radius.sm", "6px"],
        ["radius-card", "radius.md", "8px"],
        ["font-mono", "font.family.mono", "ui-monospace, sfmono-regular, consolas, monospace"],
        ["type-body", "font.size.ui", "15px"],
        ["type-caption", "font.size.caption", "13px"],
        ["space-6", "space.5", "24px"],
        ["motion-hover", "motion.duration.fast", "160ms"],
        ["motion-layer-in", "motion.duration.base", "180ms"]
    ]) {
        assert.equal(String(values.get(official)).toLowerCase(), value);
        assert.match(css, new RegExp(`--${web}:\\s*var\\(--pv-${official.replaceAll(".", "-")}\\)`));
    }
});

test("os recursos do Design System são carregados no cofre e no shell offline", async () => {
    const app = await source("../../src/PocketVault.Web/Components/App.razor");
    const offline = await source("../../src/PocketVault.Web/wwwroot/offline.html");
    const worker = await source("../../src/PocketVault.Web/wwwroot/sw.js");
    assert.match(app, /design-tokens\.css/);
    assert.match(offline, /href="\/design-tokens\.css"/);
    assert.match(worker, /"\/design-tokens\.css"/);
});
