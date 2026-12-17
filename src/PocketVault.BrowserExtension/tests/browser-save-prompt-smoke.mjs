// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Ensaio em browser real (Chrome/Edge) da barra «Guardar password?»: carrega o pacote construído e
// confirma o recurso acessível, a CSP, os imports reescritos e o isolamento. Dados sintéticos; sem rede externa.
// Uso: node tests/browser-save-prompt-smoke.mjs [--browser=chrome|edge]
import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { access, mkdtemp, readFile, rm } from "node:fs/promises";
import { createServer } from "node:http";
import { tmpdir } from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { fileURLToPath } from "node:url";

const projectRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const requested = process.argv.find(value => value.startsWith("--browser="))?.slice("--browser=".length);
const candidates = [["chrome", "C:/Program Files/Google/Chrome/Application/chrome.exe"], ["edge", "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe"]]
    .filter(([name]) => !requested || requested === name);
let executable = null;
for (const [name, file] of candidates) if (await access(file).then(() => true, () => false)) { executable = [name, file]; break; }
if (!executable) throw new Error("Nenhum browser suportado encontrado para o ensaio.");

const build = spawnSync(process.execPath, ["build.mjs"], {
    cwd: projectRoot, encoding: "utf8",
    env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: "https://vault.example.test", POCKETVAULT_PUBLIC_CLIENT_ID: "synthetic-client", POCKETVAULT_SAVE_PROMPT: "test" }
});
assert.equal(build.status, 0, build.stderr);

class Cdp {
    constructor(readable, writable) {
        this.writable = writable; this.sequence = 0; this.pending = new Map(); this.listeners = new Map(); this.buffer = "";
        readable.setEncoding("utf8");
        readable.on("data", chunk => {
            this.buffer += chunk;
            for (let end; (end = this.buffer.indexOf("\0")) >= 0;) {
                const message = JSON.parse(this.buffer.slice(0, end));
                this.buffer = this.buffer.slice(end + 1);
                if (message.method) { for (const listener of this.listeners.get(message.method) ?? []) listener(message.params, message.sessionId); continue; }
                const pending = this.pending.get(message.id);
                if (!pending) continue;
                this.pending.delete(message.id);
                if (message.error) pending.reject(new Error(message.error.message)); else pending.resolve(message.result);
            }
        });
    }
    send(method, params = {}, sessionId) {
        const id = ++this.sequence;
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => { this.pending.delete(id); reject(new Error(`CDP timeout: ${method}`)); }, 30_000);
            this.pending.set(id, { resolve: value => { clearTimeout(timer); resolve(value); }, reject: error => { clearTimeout(timer); reject(error); } });
            this.writable.write(`${JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) })}\0`);
        });
    }
}
async function until(operation, description, timeoutMs = 20_000) {
    const deadline = Date.now() + timeoutMs;
    let last;
    while (Date.now() < deadline) {
        try { const value = await operation(); if (value) return value; } catch (error) { last = error; }
        await delay(150);
    }
    throw new Error(`Tempo esgotado: ${description}${last ? ` (${last.message})` : ""}`);
}

const server = createServer((request, response) => {
    response.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
    response.end("<!doctype html><title>Pagina sintetica</title><body><form id=f><input name=u autocomplete=username><input name=p type=password></form>");
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
// Segunda origem (porta distinta) que serve a sonda de visibilidade: um documento de outra origem a
// usar o mesmo observeBarVisibility da barra, embutido pela pagina como a barra real seria.
const probeServer = createServer(async (request, response) => {
    try {
        if (request.url === "/probe.html") {
            response.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
            response.end(`<!doctype html><body style="margin:0"><div id="t" style="height:72px;background:#246"></div><script type="module">
import { observeBarVisibility } from "/mod/bar-controller.js";
const observer = observeBarVisibility(IntersectionObserver, document.querySelector("#t"), (visible, geometry) => parent.postMessage({ probe: true, visible, geometry, supported: observer.trackVisibility === true }, "*"));
</script>`);
        } else if (request.url === "/i18n/i18n.js") {
            // O controlador importa «../i18n/i18n.js» (relativo a /mod/): sem esta rota o módulo da sonda falhava a carregar.
            response.writeHead(200, { "Content-Type": "text/javascript; charset=utf-8" });
            response.end(await readFile(path.join(projectRoot, "src/i18n/i18n.js")));
        } else if (/^\/mod\/(bar-controller|bar-model)\.js$/.test(request.url ?? "")) {
            response.writeHead(200, { "Content-Type": "text/javascript; charset=utf-8" });
            response.end(await readFile(path.join(projectRoot, "src/save-prompt", request.url.slice("/mod/".length))));
        } else { response.writeHead(404); response.end(); }
    } catch { response.writeHead(500); response.end(); }
});
await new Promise(resolve => probeServer.listen(0, "127.0.0.1", resolve));
const probeUrl = `http://127.0.0.1:${probeServer.address().port}/probe.html`;
const pageUrl = `http://127.0.0.1:${server.address().port}/`;
const profile = await mkdtemp(path.join(tmpdir(), "PocketVault-save-prompt-smoke-"));
const child = spawn(executable[1], [
    `--user-data-dir=${path.join(profile, "profile")}`, "--remote-debugging-pipe", "--no-first-run", "--no-default-browser-check", "--disable-sync",
    "--disable-background-networking", "--disable-component-update", "--enable-unsafe-extension-debugging", "about:blank"
], { windowsHide: false, stdio: ["ignore", "ignore", "pipe", "pipe", "pipe"] });
const results = [];
try {
    const cdp = new Cdp(child.stdio[4], child.stdio[3]);
    await until(() => cdp.send("Browser.getVersion").then(value => value.product), "arranque do browser", 25_000);
    const { id: extensionId } = await cdp.send("Extensions.loadUnpacked", { path: path.join(projectRoot, "dist") });
    assert.match(extensionId, /^[a-p]{32}$/);
    const extensionOrigin = `chrome-extension://${extensionId}`;
    const targets = () => cdp.send("Target.getTargets").then(value => value.targetInfos);
    const tab = await until(async () => (await targets()).find(target => target.type === "page" && target.url === "about:blank"), "separador inicial");
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId: tab.targetId, flatten: true });
    await cdp.send("Runtime.enable", {}, sessionId);
    await cdp.send("Page.enable", {}, sessionId);
    const evaluate = async expression => {
        const result = await cdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true }, sessionId);
        if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description ?? "avaliacao falhou");
        return result.result?.value;
    };
    await cdp.send("Page.navigate", { url: pageUrl }, sessionId);
    await until(() => evaluate("location.origin === " + JSON.stringify(new URL(pageUrl).origin)), "pagina sintetica");
    await cdp.send("Page.bringToFront", {}, sessionId);
    await until(() => evaluate("document.visibilityState === 'visible' && document.hasFocus()"),
        "preflight: página de ensaio visível e com foco; a sonda IOv2 exige uma janela em primeiro plano");

    // 1) A barra, embutida pela página, carrega (recurso acessível), arranca e, sem pedido pendente, pede para ser removida.
    // Desde o nonce de uso único (ADR-0107 M1) uma barra embutida pela página não recebe nonce: espera 5 s e fica inerte, sem pedir
    // nada ao worker nem enviar mensagens à página (antes pedia para ser removida).
    const embeddedMessages = await evaluate(`new Promise((resolve, reject) => {
        const frame = document.createElement("iframe");
        const received = [];
        window.addEventListener("message", event => { if (event.data?.type === "pocketvault-save-prompt") received.push({ origin: event.origin, data: event.data }); });
        frame.src = ${JSON.stringify(`${extensionOrigin}/save-prompt/bar.html`)};
        frame.addEventListener("error", () => reject(new Error("frame error")));
        document.body.append(frame);
        setTimeout(() => resolve(received), 7000);
    })`);
    assert.deepEqual(embeddedMessages, [], "a barra embutida pela pagina (sem nonce) nao envia nada a pagina");
    results.push("barra embutida pela propria pagina (sem nonce) fica inerte: nao pede nada ao worker nem envia mensagens");

    // 2) Outros recursos da extensão não são acessíveis à página (o frame acaba numa página de erro).
    await evaluate(`new Promise(resolve => {
        const frame = document.createElement("iframe");
        frame.addEventListener("load", resolve);
        frame.src = ${JSON.stringify(`${extensionOrigin}/popup/index.html`)};
        document.body.append(frame);
        setTimeout(resolve, 5000);
    })`);
    await delay(500);
    const frameUrls = (await targets()).filter(target => target.type === "iframe").map(target => target.url);
    assert.ok(frameUrls.includes(`${extensionOrigin}/save-prompt/bar.html`), `barra em falta: ${JSON.stringify(frameUrls)}`);
    assert.equal(frameUrls.some(url => url.startsWith(`${extensionOrigin}/popup/`)), false, `popup acessivel: ${JSON.stringify(frameUrls)}`);
    const fetched = await evaluate(`fetch(${JSON.stringify(`${extensionOrigin}/worker/index.js`)}).then(() => "lido", () => "bloqueado")`);
    assert.equal(fetched, "bloqueado");
    results.push("popup e worker nao sao acessiveis a paginas (frame de erro, fetch bloqueado)");

    // 3) A página não consegue ler o documento da barra (origem da extensão).
    const readable = await evaluate(`(() => { const frame = document.querySelector("iframe"); try { return String(frame.contentDocument?.title ?? "nulo"); } catch { return "bloqueado"; } })()`);
    assert.ok(readable === "bloqueado" || readable === "nulo", `a pagina leu a barra: ${readable}`);
    results.push("a pagina nao le o documento da barra");

    // 3b) Content script REAL da barra em Chrome real (clickjacking de DOM, 2025): injeta-se form-detection.js + content.js na página
    // com um chrome.runtime simulado (o worker real exige uma sessão Web autenticada) e a barra real (iframe da extensão). Sem ataque a
    // barra mantém-se e nada é reportado; com uma regra da página sobre o <html> a barra fecha e reporta SAVE_PROMPT_TAMPERED.
    const detectionSource = await readFile(path.join(projectRoot, "src/save-prompt/form-detection.js"), "utf8");
    const contentSource = await readFile(path.join(projectRoot, "src/save-prompt/content.js"), "utf8");
    const runContentScript = async attackRule => {
        await cdp.send("Page.navigate", { url: pageUrl }, sessionId);
        await until(() => evaluate("document.readyState === 'complete'"), "pagina para o content script da barra");
        return evaluate(`new Promise(resolve => {
            window.__sent = [];
            // A barra real fecha-se sozinha (sem pedido no worker real): ignora essas mensagens para só medir a deteção de adulteração.
            window.addEventListener("message", event => { if (event.data?.type === "pocketvault-save-prompt") event.stopImmediatePropagation(); }, true);
            const fake = { id: "synthetic", getURL: path => ${JSON.stringify(extensionOrigin + "/")} + path, onMessage: { addListener() {} },
                sendMessage: async message => { window.__sent.push(message.type); return message.type === "SAVE_PROMPT_QUERY" ? { ok: true, show: true, nonce: "0123456789abcdef0123456789abcdef" } : { ok: true }; } };
            Object.defineProperty(window, "chrome", { value: { runtime: fake }, configurable: true });
            ${attackRule ? "const st = document.createElement('style'); st.textContent = " + JSON.stringify(attackRule) + "; document.head.append(st);" : ""}
            (0, eval)(${JSON.stringify(detectionSource)});
            (0, eval)(${JSON.stringify(contentSource)});
            window.__diag = { chrome: typeof window.chrome?.sendMessage + "/" + typeof window.chrome?.runtime, det: typeof window.PocketVaultSavePromptDetection, top: window.top === window, proto: location.protocol };
            const started = Date.now();
            const tick = () => {
                const present = !!document.querySelector('iframe[src^="${extensionOrigin}/save-prompt/bar.html"]');
                if (window.__sent.includes("SAVE_PROMPT_TAMPERED") || Date.now() - started > 2200) resolve({ present, sent: window.__sent, diag: window.__diag });
                else setTimeout(tick, 100);
            };
            setTimeout(tick, 100);
        })`);
    };
    const control = await runContentScript(null);
    assert.equal(control.present, true, "sem ataque a barra real fica no ecra: " + JSON.stringify(control));
    assert.equal(control.sent.includes("SAVE_PROMPT_TAMPERED"), false, "sem ataque nada e reportado como adulteracao (sem falsos positivos em Chrome real)");
    results.push("content script real da barra: sem ataque a barra fica e nao ha falso positivo de adulteracao");
    for (const [label, rule] of [
        ["opacity em html", "html{opacity:0.01 !important}"],
        ["mask-image em html", "html{mask-image:linear-gradient(transparent,transparent) !important}"],
        ["clip-path em html", "html{clip-path:inset(0 0 100% 0) !important}"],
        ["mix-blend-mode em html", "html{mix-blend-mode:multiply !important}"],
        ["filter em html", "html{filter:opacity(0.01) !important}"],
        ["visibility em html", "html{visibility:hidden !important}"]
    ]) {
        const attacked = await runContentScript(rule);
        assert.equal(attacked.sent.includes("SAVE_PROMPT_TAMPERED"), true, `${label}: a barra devia reportar adulteracao (${JSON.stringify(attacked.sent)})`);
        assert.equal(attacked.present, false, `${label}: a barra devia sair do ecra`);
        results.push(`content script real da barra: ${label} fecha a barra e reporta adulteracao`);
    }

    // 4) IntersectionObserver v2 real: oclusao, opacidade, recorte e translacao desativam a visibilidade que o gate exige.
    await cdp.send("Page.navigate", { url: pageUrl }, sessionId);
    await until(() => evaluate("document.readyState === 'complete' && !document.querySelector('iframe')"), "pagina limpa");
    await evaluate(`(() => {
        window.__probe = [];
        window.addEventListener("message", event => { if (event.data?.probe === true) window.__probe.push({ visible: event.data.visible, geometry: event.data.geometry, supported: event.data.supported }); });
        const frame = document.createElement("iframe");
        frame.id = "probe";
        frame.src = ${JSON.stringify(probeUrl)};
        frame.style.cssText = "position:fixed;top:0;left:0;width:600px;height:72px;border:0;z-index:2147483646";
        document.body.append(frame);
    })()`);
    const last = () => evaluate("window.__probe.at(-1) ?? null");
    const waitVisible = (expected, description) => until(async () => (await last())?.visible === expected, description, 12_000);
    await waitVisible(true, "sonda visivel no inicio");
    assert.equal((await last()).supported, true, "este browser nao suporta IntersectionObserver v2 (trackVisibility)");
    results.push("IOv2 real: a sonda de outra origem fica visivel e trackVisibility e suportado");
    const scenarios = [
        ["oclusao por elemento sobreposto", "const cover = document.createElement('div'); cover.id = 'cover'; cover.style.cssText = 'position:fixed;top:0;left:0;width:600px;height:72px;background:#fff;z-index:2147483647'; document.body.append(cover);", "document.querySelector('#cover')?.remove()"],
        ["opacidade parcial", "document.querySelector('#probe').style.opacity = '0.5'", "document.querySelector('#probe').style.opacity = '1'"],
        ["recorte (clip-path)", "document.querySelector('#probe').style.clipPath = 'inset(0 50% 0 0)'", "document.querySelector('#probe').style.clipPath = 'none'"],
        ["translacao para fora do ecra", "document.querySelector('#probe').style.transform = 'translateX(-300px)'", "document.querySelector('#probe').style.transform = 'none'"]
    ];
    for (const [name, apply, revert] of scenarios) {
        await evaluate(apply);
        await waitVisible(false, `${name}: deveria ficar nao visivel`);
        await evaluate(revert);
        await waitVisible(true, `${name}: deveria voltar a ficar visivel`);
        results.push(`IOv2 real: ${name} torna a barra nao visivel e repor devolve a visibilidade`);
    }
    // Informativo, sem afirmar: o IOv2 so notifica quando a visibilidade ou a interseccao mudam; uma
    // translacao que mantem a barra inteira no ecra pode nao gerar notificacao. A defesa nesse caso e a
    // permanencia do ponteiro/foco por elemento (testada unitariamente), nao o IOv2.
    const before = (await last()).geometry;
    const countBefore = await evaluate("window.__probe.length");
    await evaluate("document.querySelector('#probe').style.transform = 'translateX(40px)'");
    await delay(1500);
    const moved = (await evaluate("window.__probe.slice(" + countBefore + ")")).some(item => item.geometry !== before);
    results.push(`IOv2 real (informativo): translacao dentro do ecra ${moved ? "gerou" : "NAO gerou"} notificacao de geometria`);

    console.log(`${executable[0]}: ${results.length} verificacoes OK`);
    for (const line of results) console.log(` - ${line}`);
} finally {
    child.kill();
    server.close();
    probeServer.close();
    await delay(300);
    await rm(profile, { recursive: true, force: true }).catch(() => {});
}
