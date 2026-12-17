// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Auditoria de CSS: extrai os valores realmente usados (cores, raios, durações, sombras, tamanhos de letra, curvas)
// e conta ocorrências por ficheiro. Só leitura. Uso: node design-system/tools/audit-css.mjs <ficheiro.css>... [--json]
import { readFileSync } from "node:fs";

const args = process.argv.slice(2);
const asJson = args.includes("--json");
const files = args.filter(a => !a.startsWith("--"));

const patterns = {
    hex: /#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})\b/g,
    rgb: /rgba?\([^)]*\)/g,
    radius: /border-radius\s*:\s*([^;}]+)/g,
    duration: /\b(\d*\.?\d+)(ms|s)\b/g,
    easing: /cubic-bezier\([^)]*\)|\bease(?:-in-out|-in|-out)?\b|\blinear\b/g,
    shadow: /box-shadow\s*:\s*([^;}]+)/g,
    fontSize: /font-size\s*:\s*([^;}]+)/g,
    fontFamily: /font-family\s*:\s*([^;}]+)/g,
    lineHeight: /line-height\s*:\s*([^;}]+)/g,
    letterSpacing: /letter-spacing\s*:\s*([^;}]+)/g,
    minHeight: /(?:min-)?height\s*:\s*(\d+px)/g
};

function normalize(kind, raw) {
    const v = raw.trim().replace(/\s+/g, " ");
    return kind === "hex" ? v.toLowerCase() : v;
}

const result = {};
for (const file of files) {
    const css = readFileSync(file, "utf8").replace(/\/\*[\s\S]*?\*\//g, "");
    const out = {};
    for (const [kind, re] of Object.entries(patterns)) {
        const counts = new Map();
        for (const m of css.matchAll(re)) {
            const value = normalize(kind, m[1] ?? m[0]);
            counts.set(value, (counts.get(value) ?? 0) + 1);
        }
        out[kind] = [...counts.entries()].sort((a, b) => b[1] - a[1]);
    }
    result[file] = out;
}

if (asJson) {
    console.log(JSON.stringify(result, null, 2));
} else {
    for (const [file, out] of Object.entries(result)) {
        console.log(`\n=== ${file}`);
        for (const [kind, rows] of Object.entries(out))
            console.log(`${kind} (${rows.length}): ` + rows.slice(0, 18).map(([v, n]) => `${v}×${n}`).join(" | "));
    }
}
