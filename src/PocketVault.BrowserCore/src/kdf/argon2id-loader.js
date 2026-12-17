// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import argon2id from "./argon2id/lib/argon2id.js";

const MASTER_KEY_SIZE = 32;

const WASM_INITIAL_PAGES = 1040;   // 65 MiB
const WASM_MAXIMUM_PAGES = 65536;  // 4 GiB

// Minimal valid WebAssembly module containing a SIMD instruction.
// This probes runtime SIMD support without loading PocketVault's
// production Argon2id WASM asset.
const SIMD_PROBE = Uint8Array.from([
    0x00, 0x61, 0x73, 0x6D,
    0x01, 0x00, 0x00, 0x00,
    0x01, 0x05, 0x01, 0x60,
    0x00, 0x01, 0x7B,
    0x03, 0x02, 0x01, 0x00,
    0x0A, 0x0A, 0x01, 0x08,
    0x00, 0x41, 0x00,
    0xFD, 0x0F,
    0xFD, 0x62,
    0x0B
]);

function supportsWasmSimd() {
    return WebAssembly.validate(SIMD_PROBE);
}

// O cliente fornece o recurso WASM; validação, memória e KDF pertencem ao core.
export function createMasterKeyDeriver(loadWasmBytes) {
    let argon2idRuntimePromise = null;

    async function createArgon2idRuntime() {
        const memory = new WebAssembly.Memory({
            initial: WASM_INITIAL_PAGES,
            maximum: WASM_MAXIMUM_PAGES
        });

        const bytes = await loadWasmBytes(supportsWasmSimd());

        if (!WebAssembly.validate(bytes)) {
            throw new Error("PocketVault Argon2id WASM failed validation.");
        }

        const wasmModule = await WebAssembly.instantiate(
            bytes,
            {
                env: {
                    memory
                }
            }
        );

        return Object.freeze({
            memory,
            instance: wasmModule.instance
        });
    }

    async function getArgon2idRuntime() {
        if (argon2idRuntimePromise === null) {
            argon2idRuntimePromise =
                createArgon2idRuntime()
                    .catch(error => {
                        argon2idRuntimePromise = null;
                        throw error;
                    });
        }

        return argon2idRuntimePromise;
    }

    function requireUint8Array(value, name) {
        if (!(value instanceof Uint8Array)) {
            throw new TypeError(
                `${name} must be a Uint8Array.`
            );
        }
    }

    return async function deriveMasterKey(
        passwordBytes,
        salt,
        kdfParameters
    ) {
        requireUint8Array(passwordBytes, "Password");
        requireUint8Array(salt, "Salt");

        if (passwordBytes.length === 0) {
            throw new TypeError(
                "Password must not be empty."
            );
        }

        if (salt.length !== 16) {
            throw new TypeError(
                "Salt must be exactly 16 bytes."
            );
        }

        if (
            kdfParameters === null ||
            typeof kdfParameters !== "object"
        ) {
            throw new TypeError(
                "KDF parameters are required."
            );
        }

        const {
            memoryKiB,
            iterations,
            parallelism
        } = kdfParameters;

        if (
            !Number.isInteger(memoryKiB) ||
            memoryKiB < 64 * 1024 ||
            memoryKiB > 1024 * 1024
        ) {
            throw new TypeError(
                "Argon2id memory is outside the PocketVault limits."
            );
        }

        if (
            !Number.isInteger(iterations) ||
            iterations < 1 ||
            iterations > 10
        ) {
            throw new TypeError(
                "Argon2id iterations are outside the PocketVault limits."
            );
        }

        if (
            !Number.isInteger(parallelism) ||
            parallelism < 1 ||
            parallelism > 16
        ) {
            throw new TypeError(
                "Argon2id parallelism is outside the PocketVault limits."
            );
        }

        if (memoryKiB < 8 * parallelism) {
            throw new TypeError(
                "Argon2id memory is too small for the requested parallelism."
            );
        }

        const runtime =
            await getArgon2idRuntime();

        try {
            return argon2id(
                {
                    password: passwordBytes,
                    salt,
                    parallelism,
                    passes: iterations,
                    memorySize: memoryKiB,
                    tagLength: MASTER_KEY_SIZE
                },
                runtime
            );
        } finally {
            // Clear the entire reusable WASM memory, including failure paths.
            // The returned master key is a separate Uint8Array.
            new Uint8Array(
                runtime.memory.buffer
            ).fill(0);
        }
    };
}
