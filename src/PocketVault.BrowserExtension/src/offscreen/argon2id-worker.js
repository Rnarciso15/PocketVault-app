// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createMasterKeyDeriver } from "../../../PocketVault.BrowserCore/src/kdf/argon2id-loader.js";

const deriveMasterKey = createMasterKeyDeriver(async simd => {
    const variant = simd ? "simd" : "no-simd";
    const response = await fetch(new URL(`../assets/argon2id/${variant}.wasm`, import.meta.url), { cache: "no-store" });
    if (!response.ok) throw new Error("KDF_UNAVAILABLE");
    return response.arrayBuffer();
});

self.addEventListener("message", event => {
    const message = event.data;
    if (message?.type !== "DERIVE_MASTER_KEY" || typeof message.requestId !== "string") return;
    const passwordBytes = message.passwordBytes;
    const salt = message.salt;
    void (async () => {
        let masterKey = null;
        try {
            if (!(passwordBytes instanceof Uint8Array) || !(salt instanceof Uint8Array)) throw new Error("INVALID_KDF_INPUT");
            masterKey = await deriveMasterKey(passwordBytes, salt, message.kdfParameters);
            self.postMessage({ result: "PASS", requestId: message.requestId, masterKeyBuffer: masterKey.buffer }, [masterKey.buffer]);
            masterKey = null;
        } catch {
            self.postMessage({ result: "FAIL", requestId: message.requestId });
        } finally { passwordBytes?.fill?.(0); salt?.fill?.(0); masterKey?.fill(0); }
    })();
});
