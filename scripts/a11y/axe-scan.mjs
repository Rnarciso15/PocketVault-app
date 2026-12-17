// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Fase E — acessibilidade: axe-core (via @axe-core/playwright) sobre uma lista de URLs, em claro/escuro e viewport desktop/móvel.
// Corre dentro da imagem oficial do Playwright (ver Run-A11yScan.ps1); nada é instalado no repositório. Só páginas públicas/sintéticas.
//   node axe-scan.mjs <base> <saida.json> <caminho>...
import { chromium } from "playwright";
import AxeBuilder from "@axe-core/playwright";
import fs from "node:fs";

const [base, out, ...paths] = process.argv.slice(2);
const browser = await chromium.launch();
const results = [];
for (const scheme of ["light", "dark"]) {
    for (const viewport of [{ name: "desktop", width: 1280, height: 900 }, { name: "mobile", width: 375, height: 812 }]) {
        const context = await browser.newContext({ colorScheme: scheme, viewport: { width: viewport.width, height: viewport.height } });
        for (const path of paths) {
            const page = await context.newPage();
            try {
                await page.goto(base + path, { waitUntil: "networkidle", timeout: 30000 });
                const axe = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"]).analyze();
                for (const v of axe.violations)
                    results.push({ path, scheme, viewport: viewport.name, id: v.id, impact: v.impact, help: v.help, nodes: v.nodes.length,
                        sample: v.nodes.slice(0, 2).map((n) => n.target.join(" ")) });
                const focusable = await page.evaluate(() => document.querySelectorAll("a[href],button,input,select,textarea,[tabindex]:not([tabindex='-1'])").length);
                results.push({ path, scheme, viewport: viewport.name, id: "_scanned", impact: "info", help: `${axe.passes.length} regras aprovadas, ${focusable} elementos focáveis`, nodes: 0, sample: [] });
            } catch (error) {
                results.push({ path, scheme, viewport: viewport.name, id: "_error", impact: "error", help: String(error.message).split("\n")[0], nodes: 0, sample: [] });
            }
            await page.close();
        }
        await context.close();
    }
}
await browser.close();
fs.writeFileSync(out, JSON.stringify(results, null, 1));
console.log(`guardado ${results.length} linhas em ${out}`);
