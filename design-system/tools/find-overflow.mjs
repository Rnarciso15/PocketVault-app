// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Diagnóstico: lista os elementos que ultrapassam a largura da janela numa página do Help Center.
//   node design-system/tools/find-overflow.mjs /pt-PT/versoes/ 768
import { createRequire } from "node:module";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { ROOT } from "./lib/tokens.mjs";
import { startStaticServer } from "./static-server.mjs";

const repo = join(ROOT, "..");
const require = createRequire(pathToFileURL(join(repo, "docs/help-portal/site/package.json")));
const puppeteer = require("puppeteer");
const [route = "/pt-PT/", width = "768"] = process.argv.slice(2);
const server = await startStaticServer(join(repo, "docs/help-portal/site/.generated-preview"));
const browser = await puppeteer.launch({ headless: true, executablePath: process.env.PUPPETEER_EXECUTABLE_PATH ?? "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe" });
try {
    const page = await browser.newPage();
    await page.setViewport({ width: +width, height: 900 });
    // Sem «/» inicial na linha de comandos (o Git Bash converte «/x» em caminho do Windows); aceita ambos.
    await page.goto(`http://127.0.0.1:${server.port}/${route.replace(/^\/+/, "")}`, { waitUntil: "networkidle0" });
    const offenders = await page.evaluate(() => {
        const limit = document.documentElement.clientWidth;
        return [...document.querySelectorAll("body *")].map(el => ({ el, r: el.getBoundingClientRect() }))
            .filter(({ r }) => r.width > 0 && r.right > limit + 1)
            .slice(0, 12).map(({ el, r }) => `${el.tagName.toLowerCase()}${el.className ? "." + String(el.className).split(" ").join(".") : ""} right=${Math.round(r.right)} width=${Math.round(r.width)}`);
    });
    console.log(offenders.join("\n") || "sem elementos fora da janela");
} finally {
    await browser.close();
    await server.close();
}
