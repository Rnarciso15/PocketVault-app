// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import fs from "node:fs/promises";
import path from "node:path";
import assert from "node:assert/strict";
import { fileURLToPath } from "node:url";

const here =
    path.dirname(fileURLToPath(import.meta.url));

const securityRoot = path.resolve(
    here,
    "../../src/PocketVault.Web/wwwroot/security"
);

const originalFetch =
    globalThis.fetch;

const OriginalMemory =
    WebAssembly.Memory;

let capturedMemory = null;

globalThis.fetch = async input => {
    const url =
        typeof input === "string"
            ? input
            : input.url;

    const prefix = "/security/";

    if (!url.startsWith(prefix)) {
        throw new Error(
            `Unexpected fetch: ${url}`
        );
    }

    const relativePath =
        url.slice(prefix.length);

    const filePath =
        path.join(
            securityRoot,
            relativePath
        );

    const bytes =
        await fs.readFile(filePath);

    return new Response(bytes, {
        status: 200
    });
};

WebAssembly.Memory = class extends OriginalMemory {
    constructor(descriptor) {
        super(descriptor);
        capturedMemory = this;
    }
};

const password =
    new TextEncoder().encode("abc");

const salt = Uint8Array.from([
    0x00, 0x01, 0x02, 0x03,
    0x04, 0x05, 0x06, 0x07,
    0x08, 0x09, 0x0A, 0x0B,
    0x0C, 0x0D, 0x0E, 0x0F
]);

let masterKey = null;

try {
    const {
        deriveMasterKey
    } = await import(
        "../../src/PocketVault.Web/Client/security/argon2id-loader.js"
    );

    masterKey = await deriveMasterKey(
        password,
        salt,
        {
            memoryKiB: 256 * 1024,
            iterations: 3,
            parallelism: 4
        }
    );

    assert.ok(
        capturedMemory instanceof OriginalMemory,
        "Production loader did not create the expected WASM memory."
    );

    const memory =
        new Uint8Array(
            capturedMemory.buffer
        );

    const firstNonZero =
        memory.findIndex(
            value => value !== 0
        );

    assert.equal(
        firstNonZero,
        -1,
        `WASM memory was not cleared; first non-zero byte at ${firstNonZero}.`
    );

    assert.equal(
        Buffer.from(masterKey)
            .toString("hex")
            .toUpperCase(),
        "BCC241EAA9C32A78F9559D784508C84278714ADAAA982EF4D80E827C7B347F4E",
        "Returned master key was altered by WASM memory clearing."
    );

    console.log(
        "PASS: production loader clears reusable WASM memory."
    );

    console.log(
        "PASS: returned master key survives WASM memory clearing."
    );
} finally {
    password.fill(0);
    salt.fill(0);

    if (masterKey instanceof Uint8Array) {
        masterKey.fill(0);
    }

    WebAssembly.Memory =
        OriginalMemory;

    globalThis.fetch =
        originalFetch;
}
