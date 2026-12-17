// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createMasterKeyDeriver } from "../browser-core/src/kdf/argon2id-loader.js";

let wasmVariant = "unknown";
let wasmLoadMs = null;
let wasmLoadCompleted = false;

const deriveMasterKey = createMasterKeyDeriver(async simd => {
    wasmVariant = simd ? "simd" : "no-simd";
    const started = performance.now();
    const response = await fetch(new URL(`../assets/argon2id/${wasmVariant}.wasm`, import.meta.url), { cache: "no-store" });
    if (!response.ok) {
        throw new Error("wasm_fetch_failed");
    }
    const bytes = await response.arrayBuffer();
    wasmLoadMs = Math.round(performance.now() - started);
    wasmLoadCompleted = true;
    return bytes;
});

self.addEventListener("message", event => {
    const message = event.data;
    if (message?.type !== "DERIVE_MASTER_KEY" || typeof message.requestId !== "string") {
        return;
    }
    const passwordBytes = message.passwordBytes;
    const salt = message.salt;
    void (async () => {
        let masterKey = null;
        wasmVariant = "unknown";
        wasmLoadMs = null;
        wasmLoadCompleted = false;
        const started = performance.now();
        try {
            if (!(passwordBytes instanceof Uint8Array) || !(salt instanceof Uint8Array)) {
                throw new Error("invalid_worker_payload");
            }
            masterKey = await deriveMasterKey(passwordBytes, salt, message.kdfParameters);
            const metrics = {
                wasmLoaded: wasmLoadMs !== null,
                wasmVariant,
                wasmLoadMs,
                kdfMs: Math.round(performance.now() - started)
            };
            self.postMessage({ result: "PASS", requestId: message.requestId, masterKeyBuffer: masterKey.buffer, metrics }, [masterKey.buffer]);
            masterKey = null;
        } catch {
            self.postMessage({
                result: "FAIL",
                requestId: message.requestId,
                code: wasmLoadCompleted ? "wasm_execution_failed_after_load" : "wasm_load_failed"
            });
        } finally {
            passwordBytes?.fill?.(0);
            salt?.fill?.(0);
            masterKey?.fill(0);
        }
    })();
});
