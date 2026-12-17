// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import fs from "node:fs/promises";
import path from "node:path";
import assert from "node:assert/strict";
import { fileURLToPath, pathToFileURL } from "node:url";

const here =
    path.dirname(fileURLToPath(import.meta.url));

// O JS vendored entra no bundle a partir de BrowserCore; os WASM continuam servidos em wwwroot,
// nos caminhos absolutos usados pelo adaptador Web.
const productionLibraryRoot = path.resolve(
    here,
    "../../src/PocketVault.BrowserCore/src/kdf/argon2id"
);

const productionWasmRoot = path.resolve(
    here,
    "../../src/PocketVault.Web/wwwroot/security/argon2id"
);

const argon2idPath = path.join(
    productionLibraryRoot,
    "lib/argon2id.js"
);

const simdPath = path.join(
    productionWasmRoot,
    "dist/simd.wasm"
);

const noSimdPath = path.join(
    productionWasmRoot,
    "dist/no-simd.wasm"
);

const { default: argon2id } =
    await import(pathToFileURL(argon2idPath).href);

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

function fromHex(value) {
    return Uint8Array.from(
        Buffer.from(value, "hex")
    );
}

function toHex(value) {
    return Buffer.from(value)
        .toString("hex")
        .toUpperCase();
}

async function createRuntime() {
    const wasmPath =
        WebAssembly.validate(SIMD_PROBE)
            ? simdPath
            : noSimdPath;

    const wasmBytes =
        await fs.readFile(wasmPath);

    assert.equal(
        WebAssembly.validate(wasmBytes),
        true,
        "Vendored Argon2id WASM is invalid."
    );

    const memory =
        new WebAssembly.Memory({
            initial: 1040,
            maximum: 65536
        });

    const module =
        await WebAssembly.instantiate(
            wasmBytes,
            {
                env: {
                    memory
                }
            }
        );

    return {
        memory,
        instance: module.instance
    };
}

async function verifyVector(
    name,
    password,
    expectedPasswordHex,
    expectedMasterKeyHex
) {
    const passwordBytes =
        new TextEncoder().encode(password);

    const salt = fromHex(
        "000102030405060708090A0B0C0D0E0F"
    );

    let masterKey = null;
    let runtime = null;

    try {
        assert.equal(
            toHex(passwordBytes),
            expectedPasswordHex,
            `${name}: UTF-8 password bytes differ`
        );

        runtime =
            await createRuntime();

        masterKey = argon2id(
            {
                password: passwordBytes,
                salt,
                parallelism: 4,
                passes: 3,
                memorySize: 256 * 1024,
                tagLength: 32
            },
            runtime
        );

        assert.equal(
            toHex(masterKey),
            expectedMasterKeyHex,
            `${name}: derived master key differs`
        );

        console.log(`PASS: ${name}`);
    } finally {
        passwordBytes.fill(0);
        salt.fill(0);

        if (masterKey instanceof Uint8Array) {
            masterKey.fill(0);
        }

        if (runtime !== null) {
            new Uint8Array(
                runtime.memory.buffer
            ).fill(0);
        }
    }
}

await verifyVector(
    "Unicode Desktop/Web vector",
    "Pásswörd-€-synthetic",
    "50C3A1737377C3B672642DE282AC2D73796E746865746963",
    "9A9144CB8221C06D7D1527B3DBC876E62B16C6AF7C5B3C5C8876076D50FA290A"
);

await verifyVector(
    "Short-password Desktop/Web vector",
    "abc",
    "616263",
    "BCC241EAA9C32A78F9559D784508C84278714ADAAA982EF4D80E827C7B347F4E"
);

console.log(
    "PASS: production Argon2id assets match frozen Desktop vectors."
);
