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

const originalFetch = globalThis.fetch;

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
        path.join(securityRoot, relativePath);

    const bytes =
        await fs.readFile(filePath);

    return new Response(bytes, {
        status: 200
    });
};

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

async function verifyVector(
    deriveMasterKey,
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

    try {
        assert.equal(
            toHex(passwordBytes),
            expectedPasswordHex,
            `${name}: UTF-8 password bytes differ`
        );

        masterKey = await deriveMasterKey(
            passwordBytes,
            salt,
            {
                memoryKiB: 256 * 1024,
                iterations: 3,
                parallelism: 4
            }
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
    }
}

try {
    const {
        deriveMasterKey
    } = await import(
        "../../src/PocketVault.Web/Client/security/argon2id-loader.js"
    );

    await verifyVector(
        deriveMasterKey,
        "production loader Unicode Desktop/Web vector",
        "Pásswörd-€-synthetic",
        "50C3A1737377C3B672642DE282AC2D73796E746865746963",
        "9A9144CB8221C06D7D1527B3DBC876E62B16C6AF7C5B3C5C8876076D50FA290A"
    );

    await verifyVector(
        deriveMasterKey,
        "production loader short-password Desktop/Web vector",
        "abc",
        "616263",
        "BCC241EAA9C32A78F9559D784508C84278714ADAAA982EF4D80E827C7B347F4E"
    );

    console.log(
        "PASS: production Argon2id loader matches frozen Desktop vectors."
    );
} finally {
    globalThis.fetch = originalFetch;
}
