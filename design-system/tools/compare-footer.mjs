// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Prova visual da equivalência do rodapé: abre a landing (referência) e o Help Center num Chrome real, em 5 larguras,
// compara ~360 propriedades calculadas por viewport e grava capturas do rodapé de cada site.
//   node design-system/tools/compare-footer.mjs            (precisa do Help Center construído: docs/help-portal/site `node scripts/build.mjs --preview`)
// Saída: design-system/evidence/footer/<largura>-landing.png, <largura>-help.png e footer-comparison.json
// Requisitos: Chrome instalado (PUPPETEER_EXECUTABLE_PATH) e `puppeteer` do Help Center (node_modules do portal).
import { mkdirSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { ROOT } from "./lib/tokens.mjs";
import { startStaticServer } from "./static-server.mjs";

const repo = join(ROOT, "..");
const require = createRequire(pathToFileURL(join(repo, "docs/help-portal/site/package.json")));
const puppeteer = require("puppeteer");
const executablePath = process.env.PUPPETEER_EXECUTABLE_PATH ?? "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe";
const out = join(ROOT, "evidence", "footer");
mkdirSync(out, { recursive: true });

const WIDTHS = [[1920, 1080], [1440, 900], [768, 1024], [390, 844], [360, 800]];
const SELECTORS = { footer: ".site-footer", main: ".footer-main", brand: ".footer-brand .brand", logo: ".footer-brand .brand img", vault: ".footer-brand .brand-vault", tagline: ".footer-brand > p", heading: ".footer-nav h2", navLink: ".footer-nav a", legalItem: ".footer-legal a, .footer-legal button", draft: ".draft-mark", bottom: ".footer-bottom", copy: ".footer-bottom p", linkedin: ".footer-linkedin", linkedinSvg: ".footer-linkedin svg" };
const STRICT = ["color", "background-color", "font-family", "font-size", "font-weight", "line-height", "letter-spacing", "text-transform", "padding-top", "padding-right", "padding-bottom", "padding-left", "margin-top", "margin-bottom", "display", "column-gap", "row-gap", "min-height", "border-top-width", "border-top-color", "border-radius", "text-decoration-line", "justify-content", "align-items", "flex-direction", "max-width"];

const landingServer = await startStaticServer(join(repo, "marketing"));
const helpServer = await startStaticServer(join(repo, "docs/help-portal/site/.generated-preview"));
const browser = await puppeteer.launch({ headless: true, executablePath, args: ["--disable-gpu", "--hide-scrollbars"] });

const readFooter = (selectors, properties) => {
    const result = {};
    for (const [key, selector] of Object.entries(selectors)) {
        const element = document.querySelector(selector);
        if (!element) { result[key] = null; continue; }
        const style = getComputedStyle(element);
        result[key] = Object.fromEntries(properties.map(p => [p, style.getPropertyValue(p)]));
    }
    return result;
};

const report = { generatedBy: "design-system/tools/compare-footer.mjs", chrome: await browser.version(), widths: [] };
let failed = 0;
try {
    for (const [width, height] of WIDTHS) {
        const row = { width, strictDifferences: [], notes: [] };
        const data = {};
        for (const [name, server] of [["landing", landingServer], ["help", helpServer]]) {
            const page = await browser.newPage();
            await page.setViewport({ width, height, deviceScaleFactor: 1 });
            await page.emulateMediaFeatures([{ name: "prefers-reduced-motion", value: "reduce" }]);
            await page.goto(`http://127.0.0.1:${server.port}/`, { waitUntil: "networkidle0" });
            data[name] = await page.evaluate(readFooter, SELECTORS, STRICT);
            row[`${name}FooterHeight`] = await page.evaluate(() => Math.round(document.querySelector(".site-footer").getBoundingClientRect().height));
            // As navbars são fixas/sticky e taparam o topo do rodapé nas capturas estreitas: só para a captura.
            await page.evaluate(() => document.querySelectorAll(".topbar, .site-header").forEach(e => { e.style.display = "none"; }));
            const footer = await page.$(".site-footer");
            await footer.screenshot({ path: join(out, `${width}-${name}.png`) });
            await page.close();
        }
        for (const key of Object.keys(SELECTORS)) {
            if (!data.landing[key] || !data.help[key]) { row.strictDifferences.push(`${key}: elemento em falta (landing=${!!data.landing[key]}, help=${!!data.help[key]})`); continue; }
            for (const property of STRICT) {
                if (data.landing[key][property] === data.help[key][property]) continue;
                // A altura de conteúdo dos blocos de texto e a largura das colunas dependem do número de ligações: só avisa.
                row.strictDifferences.push(`${key}.${property}: landing=${data.landing[key][property]} | help=${data.help[key][property]}`);
            }
        }
        row.compared = Object.keys(SELECTORS).length * STRICT.length;
        row.equivalent = row.strictDifferences.length === 0;
        if (!row.equivalent) failed++;
        report.widths.push(row);
        console.log(`${width}px: ${row.compared - row.strictDifferences.length}/${row.compared} propriedades idênticas${row.equivalent ? "" : " — " + row.strictDifferences.slice(0, 4).join("; ")}`);
    }
} finally {
    await browser.close();
    await landingServer.close();
    await helpServer.close();
}
writeFileSync(join(out, "footer-comparison.json"), JSON.stringify(report, null, 2) + "\n");
if (failed) { console.error(`${failed} largura(s) com diferenças.`); process.exit(1); }
console.log("Rodapé equivalente em todas as larguras testadas.");
