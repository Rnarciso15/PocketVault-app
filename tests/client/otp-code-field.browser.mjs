// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Teste visual e funcional do campo do código de seis dígitos num Chrome real, com o CSS real do cofre Web, sob uma CSP
// estrita (sem 'unsafe-inline'). Corre à mão: node tests/client/otp-code-field.browser.mjs
// Cobre a regressão em que um estilo genérico de campo pintava fundo/borda por cima das células.
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import puppeteer from "../../docs/help-portal/site/node_modules/puppeteer/lib/puppeteer/puppeteer.js";

const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const css = ["design-tokens.css", "tokens.css", "app.css", "css/base.css", "css/signin.css", "css/auth.css", "css/access.css", "css/account.css"];
const cells = '<span data-otp-digit aria-hidden="true"></span>'.repeat(6);
const page = `<!doctype html><html lang="pt-PT"><meta name="viewport" content="width=device-width,initial-scale=1"><title>OTP</title>
${css.map(href => `<link rel="stylesheet" href="/${href}">`).join("")}
<div class="pv-page" data-pocketvault-vault-page data-vault-state="locked"><section class="pv-gate pv-auth"><main class="pv-auth__main">
<form class="pv-form" data-vault-login-totp><label for="vault-code">Código do Authenticator</label>
<div class="otp-code-field">${cells}<input id="vault-code" data-vault-code type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="7" aria-label="Código do Authenticator" required></div>
<button type="submit" class="pv-button pv-button--primary">Entrar com o código</button></form></main></section></div>
<script type="module" src="/entry.js"></script>`;
const entry = `import { bindOtpCodeField, setOtpInvalid } from "/otp-code-field.js"; window.violations = [];
document.addEventListener("securitypolicyviolation", e => window.violations.push(e.violatedDirective));
const input = document.querySelector("input"); bindOtpCodeField(input); window.setOtpInvalid = setOtpInvalid; window.ready = true;`;

const server = createServer(async (request, response) => {
    response.setHeader("Content-Security-Policy", "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'");
    try {
        const url = new URL(request.url, "http://x").pathname;
        if (url === "/") { response.setHeader("Content-Type", "text/html"); response.end(page); }
        else if (url === "/entry.js") { response.setHeader("Content-Type", "text/javascript"); response.end(entry); }
        else if (url === "/otp-code-field.js") { response.setHeader("Content-Type", "text/javascript"); response.end(await readFile(new URL("Client/security/otp-code-field.js", web))); }
        else if (css.includes(url.slice(1))) { response.setHeader("Content-Type", "text/css"); response.end(await readFile(new URL(`wwwroot/${url.slice(1)}`, web))); }
        else if (url === "/favicon.ico") { response.writeHead(204); response.end(); }
        else { response.writeHead(404); response.end(); }
    } catch { response.writeHead(500); response.end(); }
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));

const inspect = () => {
    const input = document.querySelector("input"), field = input.parentElement, cs = getComputedStyle(input);
    const spans = [...field.querySelectorAll("span")];
    return {
        transparent: cs.backgroundColor === "rgba(0, 0, 0, 0)" || cs.backgroundColor === "transparent", border: cs.borderTopWidth, padding: cs.paddingLeft, z: cs.zIndex,
        hits: spans.map(s => { const b = s.getBoundingClientRect(); return document.elementFromPoint(b.x + b.width / 2, b.y + b.height / 2) === input; }),
        fieldHeight: Math.round(field.getBoundingClientRect().height), cellHeights: spans.map(s => Math.round(s.getBoundingClientRect().height)),
        digits: spans.map(s => s.textContent), active: spans.map(s => s.hasAttribute("data-otp-active")), invalid: input.hasAttribute("aria-invalid"),
        overflow: document.documentElement.scrollWidth > document.documentElement.clientWidth
    };
};

let browser;
try {
    browser = await puppeteer.launch({ headless: true, executablePath: "C:/Program Files/Google/Chrome/Application/chrome.exe" });
    for (const [label, viewport, scheme] of [["desktop-escuro", { width: 1280, height: 800 }, "dark"], ["desktop-claro", { width: 1280, height: 800 }, "light"], ["mobile-escuro", { width: 390, height: 844, isMobile: true, hasTouch: true }, "dark"], ["mobile-claro", { width: 390, height: 844, isMobile: true, hasTouch: true }, "light"]]) {
        const tab = await browser.newPage(), errors = [];
        tab.on("pageerror", e => errors.push(e.message)); tab.on("console", m => { if (m.type() === "error") errors.push(m.text()); });
        await tab.setViewport(viewport); await tab.emulateMediaFeatures([{ name: "prefers-color-scheme", value: scheme }]);
        await tab.goto(`http://127.0.0.1:${server.address().port}/`, { waitUntil: "networkidle0" });
        await tab.waitForFunction(() => window.ready === true);

        const first = await tab.evaluate(inspect);
        assert.equal(first.transparent, true, `${label}: o campo real tem de ser transparente`);
        assert.equal(first.border, "0px", label); assert.equal(first.padding, "0px", label); assert.equal(first.z, "0", label);
        assert.deepEqual(first.hits, Array(6).fill(true), `${label}: o clique em cada célula tem de chegar ao campo`);
        assert.ok(first.cellHeights.every(h => h === first.fieldHeight), `${label}: células e campo com a mesma altura (${first.cellHeights} vs ${first.fieldHeight})`);
        assert.equal(first.overflow, false, `${label}: sem scroll horizontal`);

        // Escrita e avanço automático: um só campo, o cursor percorre as células.
        await tab.focus("input"); await tab.keyboard.type("123");
        let s = await tab.evaluate(inspect);
        assert.deepEqual(s.digits, ["1", "2", "3", "", "", ""], label); assert.deepEqual(s.active, [false, false, false, true, false, false], `${label}: foco avança para a célula seguinte`);
        await tab.keyboard.type("456"); s = await tab.evaluate(inspect);
        assert.deepEqual(s.digits, ["1", "2", "3", "4", "5", "6"], label);
        // Teclado: Backspace, setas, Home/End; letras não entram nas células.
        await tab.keyboard.press("Backspace"); s = await tab.evaluate(inspect); assert.deepEqual(s.digits.slice(4), ["5", ""], label);
        await tab.keyboard.press("ArrowLeft"); await tab.keyboard.press("ArrowLeft"); s = await tab.evaluate(inspect); assert.equal(s.active.indexOf(true), 3, `${label}: setas movem a célula ativa`);
        await tab.keyboard.press("Home"); s = await tab.evaluate(inspect); assert.equal(s.active.indexOf(true), 0, label);
        // Colagem do código completo (com espaços e texto), substituindo o que lá estava.
        await tab.evaluate(() => { const i = document.querySelector("input"); i.select(); const data = new DataTransfer(); data.setData("text", "Código 987 654"); i.dispatchEvent(new ClipboardEvent("paste", { clipboardData: data, bubbles: true, cancelable: true })); });
        s = await tab.evaluate(inspect); assert.deepEqual(s.digits, ["9", "8", "7", "6", "5", "4"], `${label}: colar o código completo`);
        // Tab sai do campo para o botão; o campo continua alcançável por Shift+Tab.
        await tab.keyboard.press("Tab"); assert.equal(await tab.evaluate(() => document.activeElement.tagName), "BUTTON", label);
        await tab.keyboard.down("Shift"); await tab.keyboard.press("Tab"); await tab.keyboard.up("Shift"); assert.equal(await tab.evaluate(() => document.activeElement.id), "vault-code", label);
        // Erro: aria-invalid + borda de perigo nas células; limpa ao editar.
        await tab.evaluate(() => window.setOtpInvalid(document.querySelector("input"), true));
        await new Promise(resolve => setTimeout(resolve, 400)); // a borda anima (--motion-hover)
        const border = await tab.evaluate(() => getComputedStyle(document.querySelector("span")).borderTopColor);
        const danger = await tab.evaluate(() => { const probe = document.createElement("i"); probe.style.color = getComputedStyle(document.documentElement).getPropertyValue("--danger-text"); document.body.append(probe); const c = getComputedStyle(probe).color; probe.remove(); return c; });
        assert.equal((await tab.evaluate(inspect)).invalid, true, label); assert.equal(border, danger, `${label}: células em estado de erro`);
        await tab.keyboard.press("Backspace"); assert.equal((await tab.evaluate(inspect)).invalid, false, `${label}: editar limpa o erro`);

        // Preenchimento automático do browser: pinta fundo opaco com !important por cima do campo; os dígitos continuam visíveis.
        await tab.evaluate(() => document.querySelector("input").style.setProperty("background-color", "rgb(255, 0, 0)", "important"));
        const png = await tab.screenshot({ encoding: "base64", clip: await tab.evaluate(() => { const b = document.querySelector(".otp-code-field").getBoundingClientRect(); return { x: b.x, y: b.y, width: b.width, height: b.height }; }) });
        const red = await tab.evaluate(async data => { const img = await createImageBitmap(new Blob([Uint8Array.from(atob(data), ch => ch.charCodeAt(0))], { type: "image/png" })); const c = document.createElement("canvas"); c.width = img.width; c.height = img.height; const g = c.getContext("2d"); g.drawImage(img, 0, 0); const d = g.getImageData(0, 0, c.width, c.height).data; let n = 0; for (let i = 0; i < d.length; i += 4) if (d[i] > 200 && d[i + 1] < 40 && d[i + 2] < 40) n += 1; return n; }, png);
        assert.equal(red, 0, `${label}: um fundo de preenchimento automático não pode cobrir as células`);

        assert.deepEqual(await tab.evaluate(() => window.violations), [], `${label}: sem violações de CSP`);
        assert.deepEqual(errors, [], `${label}: sem erros na consola`);
        console.log(`ok  ${label}`);
        await tab.close();
    }
} finally {
    await browser?.close(); server.close();
}
