// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Validação visual e funcional do Help Center e da landing num Chrome real, em 5 larguras.
//   node design-system/tools/capture-pages.mjs        (Help Center construído: `node scripts/build.mjs --preview` em docs/help-portal/site)
// Capturas em design-system/evidence/pages/<site>-<página>-<largura>.png; falha se houver erros de JavaScript/consola,
// pedidos falhados, transbordo horizontal, pesquisa sem resultados, visualizador de diagramas que não abre ou menu móvel avariado.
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
const out = join(ROOT, "evidence", "pages");
mkdirSync(out, { recursive: true });
const WIDTHS = [[1920, 1080], [1440, 900], [768, 1024], [390, 844], [360, 800]];

const helpRoot = join(repo, "docs/help-portal/site/.generated-preview");
const articlePath = "/pt-PT/comecar/o-que-e-pocketvault/";
const diagramPath = "/pt-PT/seguranca/seguranca-e-limites/";
const help = await startStaticServer(helpRoot);
const landing = await startStaticServer(join(repo, "marketing"));
const browser = await puppeteer.launch({ headless: true, executablePath, args: ["--disable-gpu", "--hide-scrollbars"] });
const report = { generatedBy: "design-system/tools/capture-pages.mjs", chrome: await browser.version(), checks: [] };
const failures = [];
const record = (name, ok, detail = "") => { report.checks.push({ name, ok, detail }); if (!ok) failures.push(`${name} ${detail}`); };

async function open(server, path, width, height) {
    const page = await browser.newPage();
    await page.setViewport({ width, height, deviceScaleFactor: 1 });
    await page.emulateMediaFeatures([{ name: "prefers-reduced-motion", value: "reduce" }]);
    const problems = [];
    page.on("pageerror", e => problems.push(`pageerror: ${e.message}`));
    page.on("console", m => { if (m.type() === "error") problems.push(`console: ${m.text()}`); });
    page.on("requestfailed", r => problems.push(`requestfailed: ${r.url()}`));
    page.on("response", r => { if (r.status() >= 400) problems.push(`${r.status()} ${r.url()}`); });
    await page.goto(`http://127.0.0.1:${server.port}${path}`, { waitUntil: "networkidle0" });
    return { page, problems };
}

try {
    for (const [width, height] of WIDTHS) {
        for (const [site, server, pages] of [["help", help, [["home", "/pt-PT/"], ["article", articlePath], ["releases", "/pt-PT/versoes/"], ["home-en", "/en/"], ["releases-en", "/en/releases/"]]], ["landing", landing, [["home", "/"]]]]) {
            for (const [name, path] of pages) {
                const { page, problems } = await open(server, path, width, height);
                const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
                await page.screenshot({ path: join(out, `${site}-${name}-${width}.png`), fullPage: true });
                record(`${site}/${name} ${width}px: sem erros de consola/rede`, problems.length === 0, problems.join(" | "));
                record(`${site}/${name} ${width}px: sem transbordo horizontal`, overflow <= 0, `scrollWidth excede ${overflow}px`);
                await page.close();
            }
        }
    }

    // Funcionalidade do Help Center preservada (1440 px): pesquisa, navegação e visualizador de diagramas.
    {
        const { page, problems } = await open(help, "/pt-PT/",1440, 900);
        await page.type("#search", "cofre");
        await page.waitForSelector("#search-results:not([hidden]) a", { timeout: 5000 }).catch(() => null);
        const results = await page.$$eval("#search-results a", links => links.length);
        record("Help: a pesquisa devolve resultados para «cofre»", results > 0, `resultados=${results}`);
        await page.keyboard.press("Escape");
        await page.close();

        const article = await open(help, articlePath, 1440, 900);
        record("Help: artigo sem erros", article.problems.length === 0, article.problems.join(" | "));
        await article.page.close();

        const withDiagram = await open(help, diagramPath, 1440, 900);
        const button = await withDiagram.page.$(".diagram button[data-zoom]");
        if (button) {
            await button.click();
            const opened = await withDiagram.page.$eval("#viewer", d => d.open).catch(() => false);
            record("Help: o visualizador abre ao ativar um diagrama (Mermaid renderizado)", opened === true);
            await withDiagram.page.keyboard.press("Escape");
        } else record("Help: o artigo tem um diagrama Mermaid renderizado com botão Ampliar", false, "sem .diagram button[data-zoom]");
        record("Help: artigo com diagrama sem erros", withDiagram.problems.length === 0, withDiagram.problems.join(" | "));
        await withDiagram.page.screenshot({ path: join(out, "help-diagram-1440.png"), fullPage: false });
        await withDiagram.page.close();
        record("Help: home sem erros", problems.length === 0, problems.join(" | "));
    }

    // Menu móvel (390 px).
    {
        const { page } = await open(help, "/pt-PT/",390, 844);
        await page.click(".menu-button");
        const expanded = await page.$eval(".menu-button", b => b.getAttribute("aria-expanded"));
        const sidebarVisible = await page.$eval("#sidebar", s => getComputedStyle(s).display !== "none");
        record("Help: o botão de menu abre a navegação em 390 px (aria-expanded e barra visível)", expanded === "true" && sidebarVisible, `aria-expanded=${expanded}, visível=${sidebarVisible}`);
        await page.close();
    }

    // Foco visível do rodapé por teclado (1440 px).
    {
        const { page } = await open(help, "/pt-PT/",1440, 900);
        await page.focus(".site-footer a");
        const outline = await page.$eval(".site-footer a", a => getComputedStyle(a).outlineStyle + " " + getComputedStyle(a).outlineWidth);
        record("Help: ligações do rodapé com anel de foco visível (3 px)", /solid 3px/.test(outline), outline);
        await page.close();
    }
} finally {
    await browser.close();
    await help.close();
    await landing.close();
}

writeFileSync(join(out, "pages-validation.json"), JSON.stringify(report, null, 2) + "\n");
for (const c of report.checks) if (!c.ok) console.error("FALHOU:", c.name, c.detail);
console.log(`${report.checks.filter(c => c.ok).length}/${report.checks.length} verificações passaram.`);
if (failures.length) process.exit(1);
