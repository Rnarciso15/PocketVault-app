// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import fs from "node:fs";
import setupWasm from "argon2id/lib/setup.js";

const expectedHex =
    "9A9144CB8221C06D7D1527B3DBC876E6" +
    "2B16C6AF7C5B3C5C8876076D50FA290A";

const password = new TextEncoder().encode("Pásswörd-€-synthetic");

const salt = Uint8Array.from(
    Buffer.from("000102030405060708090A0B0C0D0E0F", "hex")
);

const simd = fs.readFileSync(
    "./node_modules/argon2id/dist/simd.wasm"
);

const noSimd = fs.readFileSync(
    "./node_modules/argon2id/dist/no-simd.wasm"
);

console.log("PocketVault Browser Crypto Proof");
console.log("--------------------------------");
console.log("Password bytes:", Buffer.from(password).toString("hex").toUpperCase());
console.log("Memory:        ", "262144 KiB");
console.log("Iterations:    ", 3);
console.log("Parallelism:   ", 4);
console.log("");

const started = performance.now();

const argon2id = await setupWasm(
    importObject => WebAssembly.instantiate(simd, importObject),
    importObject => WebAssembly.instantiate(noSimd, importObject)
);

let derived = null;

try {
    derived = argon2id({
        password,
        salt,
        parallelism: 4,
        passes: 3,
        memorySize: 262144,
        tagLength: 32
    });

    const actualHex =
        Buffer.from(derived).toString("hex").toUpperCase();

    const elapsed = performance.now() - started;

    console.log("Expected:", expectedHex);
    console.log("Actual:  ", actualHex);
    console.log("");
    console.log("Time:    ", `${elapsed.toFixed(0)} ms`);

    if (actualHex !== expectedHex) {
        console.error("");
        console.error("FAIL: Desktop and WASM derived different keys.");
        process.exitCode = 1;
    } else {
        console.log("");
        console.log("PASS: byte-for-byte Argon2id interoperability.");
    }
} finally {
    password.fill(0);
    salt.fill(0);

    if (derived instanceof Uint8Array) {
        derived.fill(0);
    }
}
