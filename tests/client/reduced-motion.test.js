// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const css = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/base.css", import.meta.url), "utf8");

test("busy spinner stops moving when reduced motion is requested", () => {
    const rule = css.match(/@media\s*\(prefers-reduced-motion:\s*reduce\)\s*\{([^}]*)\}/)?.[1] ?? "";
    assert.match(rule, /\[data-busy\]\s*>\s*\.pv-spinner\s*\{[^}]*animation:\s*none\s*;/);
});
