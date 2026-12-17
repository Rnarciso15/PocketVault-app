// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Mede a derivação Argon2id de produção (256 MiB, 3 passagens, 4 vias) com o mesmo WASM e a mesma biblioteca que o
// site serve. Só mede: usa uma palavra-passe e um sal sintéticos e não imprime nenhum valor derivado.
//
//   node argon2id-timing.mjs [repetições]
//
// Corre no Node, portanto mede este computador, não um telemóvel. O tempo num telemóvel mede-se à mão: do toque em
// «Desbloquear» até o cofre aparecer.
import fs from "node:fs/promises";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const libraryRoot = path.resolve(here, "../../src/PocketVault.BrowserCore/src/kdf/argon2id");
const wasmRoot = path.resolve(here, "../../src/PocketVault.Web/wwwroot/security/argon2id");

const { default: argon2id } = await import(pathToFileURL(path.join(libraryRoot, "lib/argon2id.js")).href);

const SIMD_PROBE = Uint8Array.from([
    0x00, 0x61, 0x73, 0x6D, 0x01, 0x00, 0x00, 0x00, 0x01, 0x05, 0x01, 0x60, 0x00, 0x01, 0x7B,
    0x03, 0x02, 0x01, 0x00, 0x0A, 0x0A, 0x01, 0x08, 0x00, 0x41, 0x00, 0xFD, 0x0F, 0xFD, 0x62, 0x0B
]);

const simd = WebAssembly.validate(SIMD_PROBE);
const wasmBytes = await fs.readFile(path.join(wasmRoot, simd ? "dist/simd.wasm" : "dist/no-simd.wasm"));
const repetitions = Number(process.argv[2] ?? 3);

console.log(`SIMD: ${simd}; node ${process.version}`);
const timings = [];
for (let run = 1; run <= repetitions; run++) {
    const memory = new WebAssembly.Memory({ initial: 1040, maximum: 65536 });
    const started = performance.now();
    const { instance } = await WebAssembly.instantiate(wasmBytes, { env: { memory } });
    const key = argon2id(
        {
            password: new TextEncoder().encode("synthetic-timing-only"),
            salt: Uint8Array.from({ length: 16 }, (_, index) => index),
            parallelism: 4,
            passes: 3,
            memorySize: 256 * 1024,
            tagLength: 32
        },
        { memory, instance }
    );
    const elapsed = performance.now() - started;
    key.fill(0);
    timings.push(elapsed);
    console.log(`run ${run}: ${elapsed.toFixed(0)} ms; wasm memory ${(memory.buffer.byteLength / 1048576).toFixed(0)} MiB`);
}
timings.sort((a, b) => a - b);
console.log(`median: ${timings[Math.floor(timings.length / 2)].toFixed(0)} ms`);
