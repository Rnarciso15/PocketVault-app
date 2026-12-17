// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Compara a barra de navegação da landing (.site-header) com a do Help Center (.topbar): propriedades computadas
// do contentor, do logótipo, da marca e das ligações, em 5 larguras. Saída: design-system/evidence/navbar/navbar-comparison.json
//   node design-system/tools/compare-navbar.mjs
import { mkdirSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { ROOT } from "./lib/tokens.mjs";
import { startStaticServer } from "./static-server.mjs";

const repo = join(ROOT, "..");
const require = createRequire(pathToFileURL(join(repo, "docs/help-portal/site/package.json")));
const puppeteer = require("puppeteer");
const out = join(ROOT, "evidence", "navbar");
mkdirSync(out, { recursive: true });
const PROPS = ["height", "paddingTop", "paddingLeft", "paddingRight", "backgroundColor", "borderBottomWidth", "borderBottomColor", "position", "top", "zIndex", "backdropFilter", "gap", "fontFamily", "fontSize", "fontWeight", "letterSpacing", "lineHeight", "color", "minHeight", "borderRadius", "width"];
const SELECTORS = {
    landing: { bar: ".site-header", inner: ".site-header .header-inner, .site-header > .wrap", brand: ".site-header .brand", logo: ".site-header .brand img", link: ".site-header nav a" },
    help: { bar: ".topbar", inner: ".topbar", brand: ".topbar .brand", logo: ".topbar .brand img", link: ".topbar .nav-links a" }
};
const landing = await startStaticServer(join(repo, "marketing"));
const help = await startStaticServer(join(repo, "docs/help-portal/site/.generated-preview"));
const browser = await puppeteer.launch({ headless: true, executablePath: process.env.PUPPETEER_EXECUTABLE_PATH ?? "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe" });
const report = { generatedBy: "design-system/tools/compare-navbar.mjs", widths: {} };
try {
    for (const width of [1920, 1440, 768, 390, 360]) {
        const entry = {};
        for (const [site, server, route] of [["landing", landing, "index.html"], ["help", help, "pt-PT/"]]) {
            const page = await browser.newPage();
            await page.setViewport({ width, height: 900 });
            await page.emulateMediaFeatures([{ name: "prefers-reduced-motion", value: "reduce" }]);
            await page.goto(`http://127.0.0.1:${server.port}/${route}`, { waitUntil: "networkidle0" });
            entry[site] = await page.evaluate((selectors, props) => {
                const res = {};
                for (const [part, selector] of Object.entries(selectors)) {
                    const el = document.querySelector(selector);
                    if (!el) { res[part] = null; continue; }
                    const cs = getComputedStyle(el); const r = el.getBoundingClientRect();
                    res[part] = { ...Object.fromEntries(props.map(p => [p, cs[p]])), boxHeight: Math.round(r.height), boxWidth: Math.round(r.width) };
                }
                return res;
            }, SELECTORS[site], PROPS);
            await page.close();
        }
        entry.differences = [];
        for (const part of Object.keys(SELECTORS.landing)) {
            const a = entry.landing[part], b = entry.help[part];
            if (!a || !b) { entry.differences.push(`${part}: ausente em ${!a ? "landing" : "help"}`); continue; }
            for (const key of Object.keys(a)) if (a[key] !== b[key]) entry.differences.push(`${part}.${key}: landing=${a[key]} help=${b[key]}`);
        }
        report.widths[width] = entry;
    }
} finally {
    await browser.close(); await landing.close(); await help.close();
}
writeFileSync(join(out, "navbar-comparison.json"), JSON.stringify(report, null, 2) + "\n");
for (const [w, e] of Object.entries(report.widths)) { console.log(`\n== ${w}px: ${e.differences.length} diferenças`); for (const d of e.differences.slice(0, 40)) console.log("  " + d); }
