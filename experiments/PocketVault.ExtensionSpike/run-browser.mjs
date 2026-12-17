// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { spawn, execFileSync } from "node:child_process";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { fileURLToPath } from "node:url";

const root = path.dirname(fileURLToPath(import.meta.url));
const browserName = process.argv[2];
const expectWasmCspBlocked = process.argv.includes("--without-wasm-unsafe-eval");
const binaries = {
    chrome: process.env.POCKETVAULT_CHROME_BINARY || "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
    edge: "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe"
};
if (!Object.hasOwn(binaries, browserName)) {
    throw new Error("Usage: node run-browser.mjs chrome|edge");
}
const extensionPath = path.resolve(root, process.argv.includes("--without-wasm-unsafe-eval") ? "dist-no-wasm-csp" : "dist");
const profileRoot = await mkdtemp(path.join(os.tmpdir(), `pocketvault-mv3-${browserName}-`));
const activePortFile = path.join(profileRoot, "DevToolsActivePort");
const browserLogFile = path.join(profileRoot, "browser.log");
let browser = null;
let socket = null;
let nextCommandId = 1;
const pendingCommands = new Map();

function connectCdp(url) {
    return new Promise((resolve, reject) => {
        const ws = new WebSocket(url);
        ws.addEventListener("open", () => resolve(ws), { once: true });
        ws.addEventListener("error", () => reject(new Error("devtools_connection_failed")), { once: true });
        ws.addEventListener("message", event => {
            let packet;
            try { packet = JSON.parse(event.data); } catch { return; }
            if (packet.id && pendingCommands.has(packet.id)) {
                const handlers = pendingCommands.get(packet.id);
                pendingCommands.delete(packet.id);
                if (packet.error) {
                    handlers.reject(new Error(`devtools_command_failed:${packet.error.code}:${packet.error.message ?? "no_message"}`));
                } else {
                    handlers.resolve(packet.result);
                }
            }
        });
    });
}

function sendCommand(method, params = {}, sessionId = undefined) {
    const id = nextCommandId++;
    return new Promise((resolve, reject) => {
        const timeout = setTimeout(() => {
            pendingCommands.delete(id);
            reject(new Error(`devtools_command_timeout:${method}`));
        }, 15000);
        pendingCommands.set(id, {
            resolve: value => { clearTimeout(timeout); resolve(value); },
            reject: error => { clearTimeout(timeout); reject(error); }
        });
        socket.send(JSON.stringify({ id, method, params, ...(sessionId ? { sessionId } : {}) }));
    });
}

async function waitForDevTools() {
    const started = Date.now();
    while (Date.now() - started < 30000) {
        if (browser.exitCode !== null) {
            throw new Error(`browser_exited_before_devtools:${browser.exitCode}`);
        }
        try {
            const text = await readFile(activePortFile, "utf8");
            const [port] = text.trim().split(/\r?\n/);
            const version = await fetch(`http://127.0.0.1:${port}/json/version`).then(response => response.json());
            return { port, version };
        } catch {
            await delay(250);
        }
    }
    throw new Error("devtools_endpoint_timeout");
}

async function waitForExtensionId(port) {
    const started = Date.now();
    while (Date.now() - started < 20000) {
        const targets = await fetch(`http://127.0.0.1:${port}/json/list`).then(response => response.json());
        const target = targets.find(item => item.type === "service_worker" && item.url.endsWith("/service-worker.js"));
        if (target) {
            return target.url.slice("chrome-extension://".length, -"/service-worker.js".length);
        }
        await delay(200);
    }
    const diagnostics = await inspectExtensionsPage();
    const matching = diagnostics.extensionInfo?.find(item => item.name?.includes("PocketVault MV3 Crypto Spike"));
    if (matching?.id && matching.state === "ENABLED") {
        return matching.id;
    }
    const logText = await readFile(browserLogFile, "utf8").catch(() => "");
    const logLines = logText.split(/\r?\n/)
        .filter(line => /extension|manifest|content security|error/i.test(line))
        .slice(-20)
        .map(line => line.replaceAll(profileRoot, "<temporary-profile>").replaceAll(extensionPath, "<extension-package>"));
    throw new Error(`extension_not_discovered:${JSON.stringify({ diagnostics, browserLog: logLines })}`);
}

async function inspectExtensionsPage() {
    const { targetId } = await sendCommand("Target.createTarget", { url: "about:blank" });
    const started = Date.now();
    while (Date.now() - started < 10000) {
        const { targetInfos } = await sendCommand("Target.getTargets");
        const target = targetInfos.find(item => item.targetId === targetId && item.type === "page");
        if (target) {
            const { sessionId } = await sendCommand("Target.attachToTarget", { targetId, flatten: true });
            await sendCommand("Runtime.enable", {}, sessionId);
            await sendCommand("Page.enable", {}, sessionId);
            await sendCommand("Page.navigate", { url: "chrome://extensions" }, sessionId);
            await delay(1000);
            const result = await sendCommand("Runtime.evaluate", {
                expression: `(() => {
                    const items = [];
                    const walk = root => {
                        for (const element of root.querySelectorAll("*")) {
                            if (element.localName === "extensions-item") {
                                const data = element.data || {};
                                items.push({
                                    id: element.id || data.id || null,
                                    name: data.name || element.getAttribute("name") || null,
                                    state: data.state || null,
                                    errorText: (element.shadowRoot?.textContent || "").replace(/\\s+/g, " ").slice(0, 300)
                                });
                            }
                            if (element.shadowRoot) walk(element.shadowRoot);
                        }
                    };
                    const manager = document.querySelector("extensions-manager");
                    if (manager?.shadowRoot) walk(manager.shadowRoot);
                    return new Promise(resolve => chrome.developerPrivate.getExtensionsInfo(
                        {includeDisabled: true, includeTerminated: true},
                        extensions => resolve({
                        items,
                        extensionInfo: extensions.map(extension => ({
                            id: extension.id,
                            name: extension.name,
                            state: extension.state,
                            manifestErrors: (extension.manifestErrors || []).map(error => ({type: error.type, message: error.message.slice(0, 200)})),
                            disableReasons: extension.disableReasons || null
                        })),
                        managerReady: Boolean(manager?.shadowRoot),
                        managerText: (manager?.shadowRoot?.textContent || "").replace(/\\s+/g, " ").slice(0, 500),
                        managerDataKeys: manager?.data ? Object.keys(manager.data) : [],
                        developerPrivateAvailable: Boolean(globalThis.chrome?.developerPrivate)
                    })));
                })()`,
                awaitPromise: true,
                returnByValue: true
            }, sessionId);
            await sendCommand("Target.closeTarget", { targetId });
            return result.result?.value ?? { items: [], managerReady: false };
        }
        await delay(150);
    }
    return { items: [], managerReady: false };
}

async function openPopup(port, extensionId) {
    const { targetId } = await sendCommand("Target.createTarget", { url: `chrome-extension://${extensionId}/popup.html` });
    const started = Date.now();
    while (Date.now() - started < 15000) {
        const { targetInfos } = await sendCommand("Target.getTargets");
        const target = targetInfos.find(item => item.targetId === targetId && item.type === "page");
        if (target?.url.endsWith("/popup.html")) {
            const { sessionId } = await sendCommand("Target.attachToTarget", { targetId, flatten: true });
            await sendCommand("Runtime.enable", {}, sessionId);
            await delay(500);
            return { targetId, sessionId };
        }
        await delay(150);
    }
    throw new Error("extension_popup_target_timeout");
}

async function evaluate(expression, sessionId) {
    const result = await sendCommand("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true }, sessionId);
    if (result.exceptionDetails) {
        throw new Error("popup_script_evaluation_failed");
    }
    return result.result?.value;
}

async function clickAndRead(buttonId, sessionId, timeoutMs = 240000) {
    await evaluate(`document.querySelector(${JSON.stringify(`#${buttonId}`)}).click()`, sessionId);
    const started = Date.now();
    while (Date.now() - started < timeoutMs) {
        const resultText = await evaluate("document.querySelector('#result').textContent", sessionId);
        if (resultText && resultText !== "Ready." && !resultText.startsWith("Running")) {
            try { return JSON.parse(resultText); } catch { throw new Error("popup_result_not_json"); }
        }
        await delay(250);
    }
    throw new Error(`popup_probe_timeout:${buttonId}`);
}

async function closeTarget(targetId) {
    await sendCommand("Target.closeTarget", { targetId });
}

async function stopBrowser() {
    if (!browser || browser.exitCode !== null) {
        return;
    }
    try { browser.kill(); } catch { /* cleanup continues below */ }
    await Promise.race([
        new Promise(resolve => browser.once("exit", resolve)),
        delay(3000)
    ]);
    if (browser.exitCode === null) {
        try { execFileSync("taskkill.exe", ["/PID", String(browser.pid), "/T", "/F"], { stdio: "ignore" }); } catch { /* already exited */ }
    }
}

try {
    browser = spawn(binaries[browserName], [
        `--user-data-dir=${profileRoot}`,
        `--load-extension=${extensionPath}`,
        "--remote-debugging-port=0",
        "--remote-allow-origins=*",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-background-networking",
        "--disable-sync",
        "--disable-default-apps",
        "--enable-logging",
        `--log-file=${browserLogFile}`,
        "--window-position=-32000,-32000",
        "--window-size=720,520"
    ], { windowsHide: true, stdio: "ignore" });

    const { port, version } = await waitForDevTools();
    socket = await connectCdp(version.webSocketDebuggerUrl);
    const extensionId = await waitForExtensionId(port);
    const firstPopup = await openPopup(port, extensionId);
    const csp = await clickAndRead("csp-probe", firstPopup.sessionId);
    const direct = await clickAndRead("run-direct", firstPopup.sessionId);
    const offscreen = await clickAndRead("run-offscreen", firstPopup.sessionId);
    const beforeRestart = await clickAndRead("status", firstPopup.sessionId);
    await closeTarget(firstPopup.targetId);

    await delay(40000);
    const secondPopup = await openPopup(port, extensionId);
    const afterRestart = await clickAndRead("status", secondPopup.sessionId);
    const lock = await clickAndRead("lock", secondPopup.sessionId);

    const report = {
        browser: version.Browser,
        userAgent: version["User-Agent"],
        extensionId,
        csp,
        direct,
        offscreen,
        beforeRestart,
        afterRestart,
        lock,
        browserMode: "installed-extension-context; non-headless; isolated temporary profile"
    };
    console.log(JSON.stringify(report, null, 2));
    const expectedResults = expectWasmCspBlocked
        ? csp.wasmCompilationAllowed === false && direct.result === "FAIL" && direct.wasmLoaded === true && offscreen.result === "FAIL" && offscreen.code === "wasm_execution_failed_after_load" && lock.result === "PASS"
        : csp.wasmCompilationAllowed === true && direct.result === "PASS" && offscreen.result === "PASS" && lock.result === "PASS";
    if (!expectedResults) {
        process.exitCode = 1;
    }
} finally {
    if (socket?.readyState === WebSocket.OPEN) {
        try { socket.close(); } catch { /* cleanup continues below */ }
    }
    await stopBrowser();
    const resolvedProfile = path.resolve(profileRoot);
    if (path.dirname(resolvedProfile) === path.resolve(os.tmpdir()) && path.basename(resolvedProfile).startsWith(`pocketvault-mv3-${browserName}-`)) {
        await rm(resolvedProfile, { recursive: true, force: true });
    }
}
