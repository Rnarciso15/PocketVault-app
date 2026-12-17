// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { unlockVaultInBrowser } from "./browser-core/src/sessions/browser-unlock.js";
import { decodeHeader, decodeHex, scrubHeader } from "./fixture.js";

let cryptoKey = null;
let seenServiceWorkerInstanceId = null;
let workerRestartsObserved = 0;

function deriveMasterKeyInWorker(passwordBytes, salt, kdfParameters) {
    const worker = new Worker("./workers/argon2id-worker.js", { type: "module", name: "pocketvault-argon2id-spike" });
    const requestId = crypto.randomUUID();
    return new Promise((resolve, reject) => {
        const timeout = setTimeout(() => {
            worker.terminate();
            reject(new Error("worker_timeout"));
        }, 180000);
        worker.addEventListener("message", event => {
            if (event.data?.requestId !== requestId) {
                return;
            }
            clearTimeout(timeout);
            worker.terminate();
            if (event.data.result !== "PASS" || !(event.data.masterKeyBuffer instanceof ArrayBuffer)) {
                const failure = new Error("worker_kdf_failed");
                failure.code = event.data.code ?? "worker_kdf_failed";
                reject(failure);
                return;
            }
            resolve(Object.assign(new Uint8Array(event.data.masterKeyBuffer), {
                spikeMetrics: event.data.metrics
            }));
        });
        worker.addEventListener("error", () => {
            clearTimeout(timeout);
            worker.terminate();
            reject(new Error("worker_runtime_failed"));
        }, { once: true });
        const workerPasswordBytes = passwordBytes.slice();
        const workerSalt = salt.slice();
        try {
            worker.postMessage({
                type: "DERIVE_MASTER_KEY",
                requestId,
                passwordBytes: workerPasswordBytes,
                salt: workerSalt,
                kdfParameters: { ...kdfParameters }
            });
        } finally {
            workerPasswordBytes.fill(0);
            workerSalt.fill(0);
        }
    });
}

function equalBytes(left, right) {
    return left.length === right.length && left.every((byte, index) => byte === right[index]);
}

async function verifyCryptoKey(key) {
    const iv = Uint8Array.from([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
    const plaintext = Uint8Array.from([80, 86, 77, 86, 51, 45, 84, 69, 83, 84]);
    let ciphertext = null;
    let decrypted = null;
    try {
        ciphertext = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv }, key, plaintext));
        decrypted = new Uint8Array(await crypto.subtle.decrypt({ name: "AES-GCM", iv }, key, ciphertext));
        return equalBytes(plaintext, decrypted);
    } finally {
        iv.fill(0);
        plaintext.fill(0);
        ciphertext?.fill(0);
        decrypted?.fill(0);
    }
}

function observeServiceWorker(instanceId) {
    const restarted = seenServiceWorkerInstanceId !== null && seenServiceWorkerInstanceId !== instanceId;
    if (restarted) {
        workerRestartsObserved++;
    }
    seenServiceWorkerInstanceId = instanceId;
    return restarted;
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
    if (message?.target !== "offscreen" || sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("service-worker.js")) {
        return false;
    }
    const serviceWorkerRestarted = observeServiceWorker(message.workerInstanceId);
    if (message.type === "RUN_UNLOCK") {
        void (async () => {
            const header = decodeHeader(message.fixture.header);
            const expectedVek = decodeHex(message.fixture.expectedVek);
            let vek = null;
            let kdfMetrics = null;
            let workerFailureCode = null;
            const started = performance.now();
            try {
                const derive = async (passwordBytes, salt, parameters) => {
                    try {
                        const key = await deriveMasterKeyInWorker(passwordBytes, salt, parameters);
                        kdfMetrics = key.spikeMetrics;
                        delete key.spikeMetrics;
                        return key;
                    } catch (error) {
                        workerFailureCode = error?.code ?? null;
                        throw error;
                    }
                };
                const unlock = unlockVaultInBrowser(message.fixture.password, header, derive);
                message.fixture.password = "";
                vek = await unlock;
                const matchesFrozenVector = equalBytes(vek, expectedVek);
                cryptoKey = await crypto.subtle.importKey("raw", vek, { name: "AES-GCM" }, false, ["encrypt", "decrypt"]);
                const cryptoKeyUsable = await verifyCryptoKey(cryptoKey);
                sendResponse({
                    result: matchesFrozenVector && cryptoKeyUsable ? "PASS" : "FAIL",
                    context: "offscreen_with_worker",
                    workerReason: "WORKERS",
                    wasmLoaded: kdfMetrics?.wasmLoaded === true,
                    wasmValidatedAndInstantiated: true,
                    wasmVariant: kdfMetrics?.wasmVariant ?? "unknown",
                    wasmLoadMs: kdfMetrics?.wasmLoadMs ?? null,
                    kdfMs: kdfMetrics?.kdfMs ?? null,
                    unlockMs: Math.round(performance.now() - started),
                    cryptoKeyNonExtractable: cryptoKey.extractable === false,
                    cryptoKeyUsable,
                    serviceWorkerRestarted,
                    serviceWorkerInstanceId: message.workerInstanceId
                });
            } catch {
                cryptoKey = null;
                sendResponse({ result: "FAIL", context: "offscreen_with_worker", code: workerFailureCode ?? "unlock_failed", details: "withheld" });
            } finally {
                expectedVek.fill(0);
                vek?.fill(0);
                scrubHeader(header);
            }
        })();
        return true;
    }
    if (message.type === "CHECK_OFFSCREEN_STATUS") {
        void verifyCryptoKey(cryptoKey).then(cryptoKeyUsable => sendResponse({
            documentPresent: true,
            cryptoKeyAvailable: cryptoKey !== null,
            cryptoKeyNonExtractable: cryptoKey?.extractable === false,
            cryptoKeyUsable,
            serviceWorkerRestarted,
            workerRestartsObserved
        }), () => sendResponse({ documentPresent: true, cryptoKeyAvailable: cryptoKey !== null, cryptoKeyUsable: false }));
        return true;
    }
    if (message.type === "LOCK_OFFSCREEN") {
        cryptoKey = null;
        sendResponse({ result: "PASS", locked: true });
        return false;
    }
    return false;
});
