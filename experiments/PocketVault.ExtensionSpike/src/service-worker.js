// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { unlockVaultInBrowser } from "./browser-core/src/sessions/browser-unlock.js";
import { createMasterKeyDeriver } from "./browser-core/src/kdf/argon2id-loader.js";
import { decodeHeader, decodeHex, scrubHeader } from "./fixture.js";

const workerInstanceId = crypto.randomUUID();
let directCryptoKey = null;
let offscreenCreation = null;
let lastWasmVariant = "unknown";
let lastWasmLoaded = false;
let lastWasmLoadMs = null;

const deriveMasterKey = createMasterKeyDeriver(async simd => {
    lastWasmVariant = simd ? "simd" : "no-simd";
    lastWasmLoaded = false;
    lastWasmLoadMs = null;
    const wasmPath = simd ? "assets/argon2id/simd.wasm" : "assets/argon2id/no-simd.wasm";
    const started = performance.now();
    const response = await fetch(chrome.runtime.getURL(wasmPath), { cache: "no-store" });
    if (!response.ok) {
        throw new Error("wasm_fetch_failed");
    }
    const bytes = await response.arrayBuffer();
    lastWasmLoaded = true;
    lastWasmLoadMs = Math.round(performance.now() - started);
    return bytes;
});

function equalBytes(left, right) {
    return left.length === right.length && left.every((byte, index) => byte === right[index]);
}

async function verifyCryptoKey(cryptoKey) {
    const iv = Uint8Array.from([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
    const plaintext = Uint8Array.from([80, 86, 77, 86, 51, 45, 84, 69, 83, 84]);
    let ciphertext = null;
    let decrypted = null;
    try {
        ciphertext = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv }, cryptoKey, plaintext));
        decrypted = new Uint8Array(await crypto.subtle.decrypt({ name: "AES-GCM", iv }, cryptoKey, ciphertext));
        return equalBytes(plaintext, decrypted);
    } finally {
        iv.fill(0);
        plaintext.fill(0);
        ciphertext?.fill(0);
        decrypted?.fill(0);
    }
}

async function runDirect(fixture) {
    const header = decodeHeader(fixture.header);
    const expectedVek = decodeHex(fixture.expectedVek);
    const started = performance.now();
    let vek = null;
    try {
        const unlock = unlockVaultInBrowser(fixture.password, header, deriveMasterKey);
        fixture.password = "";
        vek = await unlock;
        const matchesFrozenVector = equalBytes(vek, expectedVek);
        directCryptoKey = await crypto.subtle.importKey("raw", vek, { name: "AES-GCM" }, false, ["encrypt", "decrypt"]);
        const cryptoKeyUsable = await verifyCryptoKey(directCryptoKey);
        return {
            result: matchesFrozenVector && cryptoKeyUsable ? "PASS" : "FAIL",
            context: "service_worker_direct",
            wasmVariant: lastWasmVariant,
            wasmLoaded: lastWasmLoaded,
            wasmLoadMs: lastWasmLoadMs,
            wasmValidatedAndInstantiated: true,
            unlockMs: Math.round(performance.now() - started),
            cryptoKeyNonExtractable: directCryptoKey.extractable === false,
            cryptoKeyUsable
        };
    } catch {
        directCryptoKey = null;
        return {
            result: "FAIL",
            context: "service_worker_direct",
            code: lastWasmLoaded ? "wasm_execution_or_unlock_failed" : "wasm_load_or_unlock_failed",
            wasmVariant: lastWasmVariant,
            wasmLoaded: lastWasmLoaded,
            wasmLoadMs: lastWasmLoadMs,
            unlockMs: Math.round(performance.now() - started),
            details: "withheld"
        };
    } finally {
        expectedVek.fill(0);
        vek?.fill(0);
        scrubHeader(header);
    }
}

async function ensureOffscreenDocument() {
    const url = chrome.runtime.getURL("offscreen.html");
    const contexts = await chrome.runtime.getContexts({ contextTypes: ["OFFSCREEN_DOCUMENT"], documentUrls: [url] });
    if (contexts.length > 0) {
        return;
    }
    if (!offscreenCreation) {
        offscreenCreation = chrome.offscreen.createDocument({
            url: "offscreen.html",
            reasons: ["WORKERS"],
            justification: "Run the packaged Argon2id Web Worker and retain the synthetic crypto session outside the suspendable service worker."
        });
    }
    try {
        await offscreenCreation;
    } finally {
        offscreenCreation = null;
    }
}

async function sendToOffscreen(message) {
    await ensureOffscreenDocument();
    const pending = chrome.runtime.sendMessage({ ...message, target: "offscreen", workerInstanceId });
    if (message.fixture) {
        message.fixture.password = "";
    }
    return pending;
}

async function runOffscreen(fixture) {
    const pending = sendToOffscreen({ type: "RUN_UNLOCK", fixture });
    const response = await pending;
    return { ...response, serviceWorkerInstanceId: workerInstanceId };
}

async function probeWasmCsp() {
    const response = await fetch(chrome.runtime.getURL("assets/argon2id/no-simd.wasm"), { cache: "no-store" });
    if (!response.ok) {
        return { result: "FAIL", wasmLoaded: false, code: "wasm_fetch_failed" };
    }
    const bytes = await response.arrayBuffer();
    try {
        await WebAssembly.compile(bytes);
        return { result: "PASS", wasmLoaded: true, wasmCompilationAllowed: true };
    } catch {
        return { result: "PASS", wasmLoaded: true, wasmCompilationAllowed: false, code: "wasm_compilation_blocked_by_runtime_policy" };
    }
}

async function checkStatus() {
    const url = chrome.runtime.getURL("offscreen.html");
    const contexts = await chrome.runtime.getContexts({ contextTypes: ["OFFSCREEN_DOCUMENT"], documentUrls: [url] });
    let offscreen = { documentPresent: false, cryptoKeyAvailable: false };
    if (contexts.length > 0) {
        offscreen = await chrome.runtime.sendMessage({ type: "CHECK_OFFSCREEN_STATUS", target: "offscreen", workerInstanceId });
    }
    return {
        result: "PASS",
        serviceWorkerInstanceId: workerInstanceId,
        directCryptoKeyRetained: directCryptoKey !== null,
        offscreen
    };
}

async function lockAll() {
    directCryptoKey = null;
    const url = chrome.runtime.getURL("offscreen.html");
    const contexts = await chrome.runtime.getContexts({ contextTypes: ["OFFSCREEN_DOCUMENT"], documentUrls: [url] });
    if (contexts.length === 0) {
        return { result: "PASS", directLocked: true, offscreenClosed: true };
    }
    const response = await chrome.runtime.sendMessage({ type: "LOCK_OFFSCREEN", target: "offscreen", workerInstanceId });
    await chrome.offscreen.closeDocument();
    const remaining = await chrome.runtime.getContexts({ contextTypes: ["OFFSCREEN_DOCUMENT"], documentUrls: [url] });
    return { result: response?.result === "PASS" && remaining.length === 0 ? "PASS" : "FAIL", directLocked: true, offscreenClosed: remaining.length === 0 };
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
    if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("popup.html")) {
        return false;
    }
    if (message?.type === "RUN_DIRECT") {
        void runDirect(message.fixture).then(sendResponse, () => sendResponse({ result: "FAIL", code: "direct_probe_failed", details: "withheld" }));
        return true;
    }
    if (message?.type === "RUN_OFFSCREEN") {
        void runOffscreen(message.fixture).then(sendResponse, () => sendResponse({ result: "FAIL", code: "offscreen_probe_failed", details: "withheld" }));
        return true;
    }
    if (message?.type === "CSP_PROBE") {
        void probeWasmCsp().then(sendResponse, () => sendResponse({ result: "FAIL", code: "csp_probe_failed", details: "withheld" }));
        return true;
    }
    if (message?.type === "CHECK_STATUS") {
        void checkStatus().then(sendResponse, () => sendResponse({ result: "FAIL", code: "status_failed", details: "withheld" }));
        return true;
    }
    if (message?.type === "LOCK") {
        void lockAll().then(sendResponse, () => sendResponse({ result: "FAIL", code: "lock_failed", details: "withheld" }));
        return true;
    }
    return false;
});

chrome.runtime.onInstalled.addListener(() => {});
