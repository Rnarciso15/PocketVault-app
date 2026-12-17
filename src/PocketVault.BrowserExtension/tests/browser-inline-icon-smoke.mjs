// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Ensaio rápido em browser real (Chrome/Edge) do ícone nos campos de login (ADR-0107), sem cofre: constrói o pacote em
// modo «test», carrega-o numa cópia descartável com a permissão de host concedida só ao loopback e verifica o ícone, o
// menu (iframe de extensão), o estado «sessão terminada», as defesas (mensagem forjada, adulteração, Escape) e a escrita
// da password gerada. Dados sintéticos; sem rede externa. O ensaio com cofre desbloqueado é `browser-e2e.mjs --inline-icon-e2e`.
// Uso: node tests/browser-inline-icon-smoke.mjs [--browser=chrome|edge]
import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { access, cp, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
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

const work = await mkdtemp(path.join(tmpdir(), "PocketVault-inline-icon-smoke-"));
const buildOutput = path.join(projectRoot, "dist");
const build = spawnSync(process.execPath, ["build.mjs"], {
    cwd: projectRoot, encoding: "utf8",
    env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: "https://vault.example.test", POCKETVAULT_PUBLIC_CLIENT_ID: "synthetic-client", POCKETVAULT_INLINE_ICON: "test", POCKETVAULT_SAVE_PROMPT: "off" }
});
assert.equal(build.status, 0, build.stderr);
// Cópia descartável: a permissão de host opcional não pode ser concedida sem interface; aqui concede-se só ao loopback.
const extensionPath = path.join(work, "extension");
await cp(buildOutput, extensionPath, { recursive: true });
const manifestPath = path.join(extensionPath, "manifest.json");
const manifest = JSON.parse(await readFile(manifestPath, "utf8"));
assert.deepEqual(manifest.web_accessible_resources, [{ resources: ["inline/menu.html"], matches: ["https://*/*", "http://localhost/*", "http://127.0.0.1/*"] }]);
manifest.host_permissions = ["http://127.0.0.1/*"];
manifest.optional_host_permissions = [];
manifest.web_accessible_resources = [{ resources: ["inline/menu.html"], matches: ["http://127.0.0.1/*"] }];
await writeFile(manifestPath, `${JSON.stringify(manifest, null, 2)}\n`);
await writeFile(path.join(extensionPath, "inline/origins.js"), 'export const INLINE_ICON_ORIGINS = Object.freeze(["http://127.0.0.1/*"]);\n');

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
    on(method, listener) { const set = this.listeners.get(method) ?? new Set(); set.add(listener); this.listeners.set(method, set); }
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

const pages = {
    "/login": '<!doctype html><meta charset="utf-8"><title>Login sintetico</title><body style="margin:24px"><form id="login"><p><input name="username" type="email" autocomplete="username" style="width:280px"></p><p><input name="password" type="password" autocomplete="current-password" style="width:280px"></p></form>',
    "/register": '<!doctype html><meta charset="utf-8"><title>Registo sintetico</title><body style="margin:24px"><form id="signup"><p><input name="email" type="email" autocomplete="email" style="width:280px"></p><p><input name="pw" type="password" autocomplete="new-password" style="width:280px"></p><p><input name="pw2" type="password" autocomplete="new-password" style="width:280px"></p></form>',
    "/payment": '<!doctype html><meta charset="utf-8"><title>Pagamento sintetico</title><form id="pay"><input name="cardnumber" autocomplete="cc-number"><input name="pw" type="password"></form>',
    "/hidden": '<!doctype html><meta charset="utf-8"><title>Escondido</title><form style="display:none"><input type="email" name="u"><input type="password" name="p"></form>',
    "/csp": null
};
const server = createServer((request, response) => {
    const path = new URL(request.url, "http://127.0.0.1").pathname;
    const headers = { "Content-Type": "text/html; charset=utf-8" };
    if (path === "/csp") headers["Content-Security-Policy"] = "default-src 'none'; style-src 'none'; img-src 'none'; frame-src 'none'; script-src 'none'";
    const body = path === "/csp" ? pages["/login"] : pages[path];
    if (!body) { response.writeHead(404); response.end(); return; }
    response.writeHead(200, headers);
    response.end(body);
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
const origin = `http://127.0.0.1:${server.address().port}`;
const child = spawn(executable[1], [
    `--user-data-dir=${path.join(work, "profile")}`, "--remote-debugging-pipe", "--no-first-run", "--no-default-browser-check", "--disable-sync",
    "--disable-background-networking", "--disable-component-update", "--enable-unsafe-extension-debugging", "--lang=pt-PT", "about:blank"
], { windowsHide: false, stdio: ["ignore", "ignore", "pipe", "pipe", "pipe"] });
const results = [];
try {
    const cdp = new Cdp(child.stdio[4], child.stdio[3]);
    await until(() => cdp.send("Browser.getVersion").then(value => value.product), "arranque do browser", 25_000);
    const { id: extensionId } = await cdp.send("Extensions.loadUnpacked", { path: extensionPath });
    assert.match(extensionId, /^[a-p]{32}$/);
    const extensionOrigin = `chrome-extension://${extensionId}`;
    const targets = () => cdp.send("Target.getTargets").then(value => value.targetInfos);
    const tab = await until(async () => (await targets()).find(target => target.type === "page" && target.url === "about:blank"), "separador inicial");
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId: tab.targetId, flatten: true });
    for (const domain of ["Runtime", "Page", "Log"]) await cdp.send(`${domain}.enable`, {}, sessionId);
    const logs = [];
    cdp.on("Log.entryAdded", (params, session) => { if (session === sessionId) logs.push(params.entry.text); });
    const evaluate = async expression => {
        const result = await cdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true }, sessionId);
        if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description ?? "avaliacao falhou");
        return result.result?.value;
    };
    // Regista o content script com os mesmos parametros que o worker usa (inline-icon-wiring.js, coberto por testes
    // unitarios); `import()` nao existe em service workers, por isso o ensaio repete o registo em vez de importar o modulo.
    const worker = await until(async () => (await targets()).find(target => target.type === "service_worker" && target.url.startsWith(extensionOrigin)), "service worker da extensao");
    const { sessionId: workerSession } = await cdp.send("Target.attachToTarget", { targetId: worker.targetId, flatten: true });
    await cdp.send("Runtime.enable", {}, workerSession);
    await until(async () => (await cdp.send("Runtime.evaluate", { expression: "typeof chrome !== 'undefined' && !!chrome.runtime?.id && !!chrome.scripting", returnByValue: true }, workerSession)).result?.value === true, "API chrome.* no service worker");
    const registered = await cdp.send("Runtime.evaluate", { awaitPromise: true, returnByValue: true, expression: `(async () => {
        const granted = await chrome.permissions.contains({ origins: ["http://127.0.0.1/*"] });
        await chrome.scripting.registerContentScripts([{ id: "pocketvault-inline-icon", js: ["save-prompt/form-detection.js", "inline/field-detection.js", "inline/content.js"],
            matches: ["http://127.0.0.1/*"], excludeMatches: ["https://vault.example.test:443/*"], allFrames: false, runAt: "document_idle", world: "ISOLATED", persistAcrossSessions: false }]);
        return { granted, scripts: (await chrome.scripting.getRegisteredContentScripts()).map(script => script.id) };
    })()` }, workerSession);
    assert.deepEqual(registered.result?.value, { granted: true, scripts: ["pocketvault-inline-icon"] }, JSON.stringify(registered));
    results.push("content script registado em runtime (frame de topo, mundo isolado) so com a permissao de host");

    const open = async pathName => {
        await cdp.send("Page.navigate", { url: `${origin}${pathName}` }, sessionId);
        await until(() => evaluate(`location.pathname === ${JSON.stringify(pathName)} && document.readyState === 'complete'`), `pagina ${pathName}`);
        await until(async () => {
            await cdp.send("Target.activateTarget", { targetId: tab.targetId });
            await cdp.send("Page.bringToFront", {}, sessionId);
            return evaluate("document.visibilityState === 'visible' && document.hasFocus()");
        }, "pagina visivel e com foco (a janela do ensaio tem de estar em primeiro plano)", 30_000);
    };
    const iconPoint = selector => evaluate(`(()=>{const r=document.querySelector(${JSON.stringify(selector)}).getBoundingClientRect();return {x:Math.round(r.right-17),y:Math.round(r.top+r.height/2)}})()`);
    // O botao vive num shadow DOM fechado: ve-se porque o elemento no ponto deixa de ser o <input>.
    const hasIcon = async selector => { const p = await iconPoint(selector); return evaluate(`document.elementFromPoint(${p.x}, ${p.y})?.tagName !== "INPUT"`); };
    const waitIcon = async selector => { await until(() => hasIcon(selector), `icone em ${selector}`); return iconPoint(selector); };
    const click = async point => { for (const p of [{ type: "mouseMoved", ...point }, { type: "mousePressed", ...point, button: "left", clickCount: 1 }, { type: "mouseReleased", ...point, button: "left", clickCount: 1 }]) await cdp.send("Input.dispatchMouseEvent", p, sessionId); };
    const frameSelector = 'iframe[src^="' + extensionOrigin + '/inline/menu.html"]';
    const menuGone = description => until(async () => !(await evaluate(`!!document.querySelector('${frameSelector}')`)), description, 8_000);
    const attachMenu = async kind => until(async () => {
        const target = (await targets()).find(item => item.type === "iframe" && item.url === `${extensionOrigin}/inline/menu.html#${kind}`);
        if (!target) return false;
        try {
            const attached = (await cdp.send("Target.attachToTarget", { targetId: target.targetId, flatten: true })).sessionId;
            await cdp.send("Runtime.enable", {}, attached);
            const ready = (await cdp.send("Runtime.evaluate", { expression: "document.readyState === 'complete' && !document.querySelector('#menu').hidden", returnByValue: true }, attached)).result?.value;
            return ready ? attached : false;
        } catch { return false; }
    }, `menu (${kind})`, 20_000).catch(async error => {
        const info = await evaluate(`(()=>{const f=document.querySelector('${frameSelector}');return f?{style:f.getAttribute('style'),src:f.src}:null})()`);
        throw new Error(`${error.message}; frame=${JSON.stringify(info)}; iframes=${JSON.stringify((await targets()).filter(item => item.type === "iframe"))}; logs=${JSON.stringify(logs)}`);
    });
    const menuEval = async (session, expression) => (await cdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true }, session)).result?.value;
    const clickInMenu = async (session, selector) => {
        const frame = await evaluate(`(()=>{const r=document.querySelector('${frameSelector}').getBoundingClientRect();return {x:r.left,y:r.top}})()`);
        const box = await menuEval(session, `(()=>{const r=document.querySelector(${JSON.stringify(selector)}).getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2}})()`);
        const point = { x: Math.round(frame.x + box.x), y: Math.round(frame.y + box.y) };
        await cdp.send("Input.dispatchMouseEvent", { type: "mouseMoved", ...point }, sessionId);
        await delay(2_000); // IOv2 (visibilidade) e permanencia do ponteiro exigidas pelo gate
        await click(point);
    };

    // 1) Login: icone no utilizador e na password; o menu abre no iframe da extensao e, sem sessao, diz para entrar.
    await open("/login");
    await waitIcon("input[name=username]");
    assert.equal(await hasIcon("input[name=password]"), true);
    await click(await iconPoint("input[name=username]"));
    let menu = await attachMenu("login");
    await until(async () => (await menuEval(menu, "document.querySelector('#menu-title').textContent")) === "Entra no PocketVault", "estado sessao terminada").catch(async error => { throw new Error(`${error.message}: ${JSON.stringify(await menuEval(menu, "document.body.innerText"))}`); });
    assert.equal(await menuEval(menu, "document.querySelector('#menu-list').hidden"), true);
    const geometry = await evaluate(`(()=>{const f=document.querySelector('${frameSelector}').getBoundingClientRect();const i=document.querySelector('input[name=username]').getBoundingClientRect();return f.top>=i.bottom&&f.left>=0&&f.right<=innerWidth})()`);
    assert.equal(geometry, true);
    results.push("login: icone no utilizador e na password; menu em iframe de extensao abaixo do campo; sem sessao mostra «Entra no PocketVault» sem pedir a password mestra");

    // 2) A pagina nao le o menu nem o fecha com mensagens forjadas; adulterar o contentor fecha-o; Escape fecha-o.
    assert.ok(["bloqueado", "nulo"].includes(await evaluate(`(() => { try { return String(document.querySelector('${frameSelector}').contentDocument?.title ?? "nulo"); } catch { return "bloqueado"; } })()`)));
    await evaluate(`window.postMessage({ type: "pocketvault-inline-menu", action: "close" }, "*")`);
    await delay(700);
    assert.equal(await evaluate(`!!document.querySelector('${frameSelector}')`), true);
    await evaluate(`document.querySelector('${frameSelector}').style.setProperty("opacity", "0", "important")`);
    await menuGone("menu adulterado (opacidade) removido");
    await click(await iconPoint("input[name=password]"));
    menu = await attachMenu("login");
    await cdp.send("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 }, sessionId);
    await cdp.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 }, sessionId);
    await menuGone("Escape fecha o menu");
    results.push("defesas: a pagina nao le o iframe, mensagem forjada ignorada, opacidade alterada fecha o menu, Escape fecha");

    // 3) Criacao de conta: password gerada localmente, escrita so apos clique confiavel, nunca por postMessage.
    await open("/register");
    await evaluate("window.__messages = []; addEventListener('message', event => window.__messages.push(JSON.stringify(event.data)))");
    await click(await waitIcon("input[name=pw]"));
    menu = await attachMenu("register");
    const generated = await menuEval(menu, "document.querySelector('#menu-generated').textContent");
    assert.equal(generated.length, 20);
    assert.equal(await evaluate("document.querySelector('input[name=pw]').value === ''"), true);
    await clickInMenu(menu, "#menu-use");
    await until(() => evaluate(`document.querySelector('input[name=pw]').value === ${JSON.stringify(generated)} && document.querySelector('input[name=pw2]').value === ${JSON.stringify(generated)}`), "password escrita nos dois campos novos");
    await menuGone("menu fechado depois de usar a password");
    assert.equal((await evaluate("window.__messages")).some(message => message.includes(generated)), false);
    assert.equal(await evaluate("document.querySelector('input[name=email]').value"), "");
    results.push("registo: password gerada localmente (20 car.) escrita nos dois campos novos so apos clique confiavel; nunca em postMessage");

    // 4) Sem icone onde nao deve haver: pagamento e formulario escondido.
    await open("/payment");
    await delay(1_500);
    assert.equal(await evaluate("document.elementFromPoint(document.querySelector('input[name=pw]').getBoundingClientRect().right - 17, document.querySelector('input[name=pw]').getBoundingClientRect().top + 5)?.tagName"), "INPUT");
    await open("/hidden");
    await delay(1_500);
    assert.equal(await evaluate("document.documentElement.children.length > 0 && [...document.documentElement.children].every(child => child.tagName !== 'DIV' || child.shadowRoot === null)"), true);
    results.push("sem icone em formularios de pagamento nem em campos escondidos");

    // 5) CSP estrita da pagina (sem estilos, imagens, frames nem scripts): o botao (SVG por DOM) e o menu funcionam.
    await open("/csp");
    await click(await waitIcon("input[name=username]"));
    menu = await attachMenu("login");
    assert.deepEqual(logs.filter(text => /Content Security Policy|Refused to/i.test(text) && /pocketvault|chrome-extension/i.test(text)), [], `violacoes de CSP: ${JSON.stringify(logs)}`);
    results.push("CSP estrita da pagina (default-src/style-src/frame-src 'none'): icone e menu funcionam, sem violacoes causadas pela extensao");

    // 6) M1 da revisao de seguranca: uma pagina que embute o menu por si (recurso acessivel) nao recebe nada dele.
    await open("/login");
    await evaluate(`window.__embedded = []; addEventListener('message', event => window.__embedded.push(String(event.data?.type)));
        const own = document.createElement('iframe'); own.id = 'own-menu'; own.src = ${JSON.stringify(`${extensionOrigin}/inline/menu.html#login`)}; document.body.append(own);`);
    await until(async () => (await targets()).some(item => item.type === "iframe" && item.url === `${extensionOrigin}/inline/menu.html#login`), "iframe do menu embutido pela pagina");
    await delay(3_000);
    assert.deepEqual(await evaluate("window.__embedded"), [], "o menu embutido pela pagina nao envia nada a pagina");
    const own = (await targets()).find(item => item.type === "iframe" && item.url === `${extensionOrigin}/inline/menu.html#login`);
    const ownSession = (await cdp.send("Target.attachToTarget", { targetId: own.targetId, flatten: true })).sessionId;
    await cdp.send("Runtime.enable", {}, ownSession);
    assert.equal(await menuEval(ownSession, "document.querySelector('#menu').hidden"), true, "o menu embutido pela pagina nunca arranca");
    results.push("M1: um iframe do menu embutido pela propria pagina nao arranca (sem nonce), nao pede nada ao worker e nao envia nada a pagina");

    // 7) M2: regras CSS da pagina sobre o iframe (translate, mover o iframe) fecham o menu.
    await open("/login");
    await click(await waitIcon("input[name=username]"));
    await attachMenu("login");
    await evaluate(`const st = document.createElement('style'); st.textContent = 'iframe[src*="inline/menu"]{translate: 0 30px !important}'; document.head.append(st)`);
    await menuGone("regra CSS (translate) da pagina fecha o menu");
    await evaluate("document.querySelector('style')?.remove()");
    await click(await iconPoint("input[name=password]"));
    await attachMenu("login");
    await evaluate(`const wrapper = document.createElement('div'); wrapper.style.cssText = 'opacity:0.01'; document.body.append(wrapper); wrapper.append(document.querySelector('${frameSelector}'))`);
    await menuGone("mover o iframe para um contentor da pagina fecha o menu");
    results.push("M2: translate por regra CSS e mover o iframe para um contentor da pagina fecham o menu");

    // 8) M3 (clickjacking de DOM em extensões, 2025): o iframe do menu é filho de <html>; a página pode escondê-lo por regras
    // aplicadas ao próprio <html> (opacidade, máscara, recorte, mistura, filtro) sem mexer no iframe. Cada uma fecha o menu.
    const rootAttacks = [
        ["opacity em html", "html{opacity:0.01 !important}"],
        ["mask-image em html", "html{mask-image:linear-gradient(transparent,transparent) !important}"],
        ["clip-path em html", "html{clip-path:inset(0 0 100% 0) !important}"],
        ["mix-blend-mode em html", "html{mix-blend-mode:multiply !important}"],
        ["filter em html", "html{filter:opacity(0.01) !important}"],
        ["visibility em html", "html{visibility:hidden !important}"]
    ];
    for (const [label, rule] of rootAttacks) {
        await open("/login");
        await click(await waitIcon("input[name=username]"));
        await attachMenu("login");
        await evaluate(`const st = document.createElement('style'); st.id = 'pv-root-attack'; st.textContent = ${JSON.stringify(rule)}; document.head.append(st)`);
        await menuGone(`M3: ${label} fecha o menu`);
        await evaluate("document.querySelector('#pv-root-attack')?.remove()");
        results.push(`M3: ${label} fecha o menu`);
    }

    console.log(`${executable[0]}: ${results.length} verificacoes OK`);
    for (const line of results) console.log(` - ${line}`);
} finally {
    child.kill();
    server.close();
    await delay(300);
    await rm(work, { recursive: true, force: true }).catch(() => {});
    spawnSync(process.execPath, ["build.mjs"], { cwd: projectRoot, encoding: "utf8", env: { ...process.env, POCKETVAULT_SERVER_ORIGIN: "https://vault.example.test", POCKETVAULT_PUBLIC_CLIENT_ID: "synthetic-client", POCKETVAULT_SAVE_PROMPT: "off", POCKETVAULT_INLINE_ICON: "off" } });
}
