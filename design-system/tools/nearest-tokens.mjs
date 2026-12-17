// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Auxiliar de auditoria: para cada cor residual da landing, indica os tokens opacos mais próximos (distância RGB) e o contraste com o fundo.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { ROOT, loadTokens, resolveTokens, parseColor } from "./lib/tokens.mjs";

const { values } = resolveTokens(loadTokens().flat);
const residuals = Object.keys(JSON.parse(readFileSync(join(ROOT, "tests/landing-residuals.json"), "utf8")).hex);
const opaque = [...values].filter(([id, v]) => /^#[0-9a-f]{6}$/i.test(String(v)) && id.startsWith("color."));
for (const hex of residuals) {
    const { r, g, b } = parseColor(hex);
    const ranked = opaque.map(([id, v]) => { const c = parseColor(String(v)); return [id, String(v), Math.hypot(r - c.r, g - c.g, b - c.b)]; })
        .sort((a, b) => a[2] - b[2]).slice(0, 2);
    console.log(`${hex}  ${ranked.map(([id, v, d]) => `${id}=${v} (Δ${d.toFixed(0)})`).join("  |  ")}`);
}
