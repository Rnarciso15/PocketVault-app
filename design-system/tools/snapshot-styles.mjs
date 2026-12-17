// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Equivalência visual antes/depois de uma refatoração de CSS: grava (ou compara) as cores computadas de todos os elementos
// de várias páginas, em 3 larguras, incluindo estados focados.
//   node design-system/tools/snapshot-styles.mjs save    <ficheiro.json> <raiz-estática> <rota...>
//   node design-system/tools/snapshot-styles.mjs compare <ficheiro.json> <raiz-estática> <rota...>
// Rotas sem «/» inicial (o Git Bash converte «/x» num caminho do Windows).
import { readFileSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { isAbsolute, join, resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { ROOT } from "./lib/tokens.mjs";
import { startStaticServer } from "./static-server.mjs";

const repo = join(ROOT, "..");
const require = createRequire(pathToFileURL(join(repo, "docs/help-portal/site/package.json")));
const puppeteer = require("puppeteer");
const [mode, file, rootArg, ...routes] = process.argv.slice(2);
if (!["save", "compare"].includes(mode) || !file || !rootArg || routes.length === 0) throw new Error("uso: save|compare <json> <raiz> <rota...>");
const root = isAbsolute(rootArg) ? rootArg : resolve(repo, rootArg);
const PROPS = ["color", "backgroundColor", "borderTopColor", "borderRightColor", "borderBottomColor", "borderLeftColor", "outlineColor", "fill", "boxShadow", "opacity", "fontSize", "fontFamily", "fontWeight", "lineHeight", "borderRadius", "height", "paddingTop", "paddingLeft"];

const server = await startStaticServer(root);
const browser = await puppeteer.launch({ headless: true, executablePath: process.env.PUPPETEER_EXECUTABLE_PATH ?? "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe" });
const result = {};
try {
    for (const route of routes) for (const width of [1440, 768, 390]) {
        const page = await browser.newPage();
        await page.setViewport({ width, height: 900 });
        await page.emulateMediaFeatures([{ name: "prefers-reduced-motion", value: "reduce" }]);
        await page.goto(`http://127.0.0.1:${server.port}/${route}`, { waitUntil: "networkidle0" });
        result[`${route}@${width}`] = await page.evaluate(props => {
            const out = {};
            const path = el => { const parts = []; for (let n = el; n && n.nodeType === 1 && parts.length < 6; n = n.parentElement) { const i = n.parentElement ? [...n.parentElement.children].indexOf(n) : 0; parts.unshift(`${n.tagName.toLowerCase()}${n.id ? "#" + n.id : ""}:${i}`); } return parts.join(">"); };
            for (const el of document.querySelectorAll("body, body *")) {
                const cs = getComputedStyle(el);
                out[path(el)] = props.map(p => cs[p]).join("|");
            }
            return out;
        }, PROPS);
        await page.close();
    }
} finally {
    await browser.close();
    await server.close();
}

if (mode === "save") {
    writeFileSync(file, JSON.stringify(result));
    console.log(`Instantâneo gravado: ${Object.keys(result).length} vistas, ${Object.values(result).reduce((n, v) => n + Object.keys(v).length, 0)} elementos.`);
} else {
    const before = JSON.parse(readFileSync(file, "utf8"));
    let compared = 0;
    const diffs = [];
    for (const view of Object.keys(before)) {
        for (const [key, value] of Object.entries(before[view])) {
            compared++;
            const now = result[view]?.[key];
            if (now !== value) diffs.push(`${view} ${key}\n   antes ${value}\n   agora ${now}`);
        }
        const extra = Object.keys(result[view] ?? {}).filter(key => !(key in before[view]));
        if (extra.length) diffs.push(`${view}: ${extra.length} elementos novos`);
    }
    console.log(`${compared} elementos comparados; diferenças: ${diffs.length}`);
    for (const d of diffs.slice(0, 15)) console.log(d);
    if (diffs.length) process.exit(1);
}
