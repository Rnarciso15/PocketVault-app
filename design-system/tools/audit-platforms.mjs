// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Inventário de cores fora do Design System nas outras plataformas (só leitura): Web (CSS), extensão (CSS), Desktop (XAML).
//   node design-system/tools/audit-platforms.mjs
import { readFileSync, readdirSync, statSync } from "node:fs";
import { join, relative } from "node:path";
import { ROOT, loadTokens, resolveTokens } from "./lib/tokens.mjs";

const repo = join(ROOT, "..");
const { values } = resolveTokens(loadTokens().flat);
const known = new Set([...values.values()].map(v => String(v).toLowerCase()));
const walk = (dir, ext, out = []) => {
    for (const name of readdirSync(dir)) {
        if (["node_modules", "bin", "obj", "dist", ".git", ".generated-preview", ".generated-production"].includes(name)) continue;
        const path = join(dir, name);
        statSync(path).isDirectory() ? walk(path, ext, out) : ext.some(e => name.endsWith(e)) && out.push(path);
    }
    return out;
};
const normalize = hex => (hex.length === 4 ? "#" + [...hex.slice(1)].map(c => c + c).join("") : hex).toLowerCase();
const targets = [
    ["Web (CSS)", join(repo, "src/PocketVault.Web"), [".css"]],
    ["Extensão (CSS)", join(repo, "src/PocketVault.BrowserExtension/src"), [".css"]],
    ["Desktop (XAML)", join(repo, "src/PocketVault.App"), [".xaml"]]
];
for (const [label, dir, ext] of targets) {
    let total = 0, inTokens = 0;
    const distinct = new Map();
    const perFile = [];
    for (const file of walk(dir, ext)) {
        const text = readFileSync(file, "utf8").replace(/\/\*[\s\S]*?\*\//g, "").replace(/<!--[\s\S]*?-->/g, "");
        const hexes = [...text.matchAll(/#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})\b/g)].map(m => normalize(m[0].length === 9 ? "#" + m[0].slice(3) : m[0]));
        if (hexes.length) perFile.push([relative(repo, file), hexes.length]);
        for (const hex of hexes) { total++; if (known.has(hex)) inTokens++; distinct.set(hex, (distinct.get(hex) ?? 0) + 1); }
    }
    console.log(`\n== ${label}: ${total} usos de cor literal, ${distinct.size} valores distintos, ${inTokens} usos coincidem com um token`);
    console.log("   ficheiros com mais cores:", perFile.sort((a, b) => b[1] - a[1]).slice(0, 5).map(([f, n]) => `${f} (${n})`).join("; "));
    console.log("   valores mais usados:", [...distinct].sort((a, b) => b[1] - a[1]).slice(0, 6).map(([h, n]) => `${h}×${n}`).join(" "));
}
