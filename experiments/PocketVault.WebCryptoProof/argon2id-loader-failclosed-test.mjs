// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";

const requestedPaths = [];

const originalFetch = globalThis.fetch;

globalThis.fetch = async input => {
    const url =
        typeof input === "string"
            ? input
            : input.url;

    requestedPaths.push(url);

    if (
        url.endsWith(
            "/security/argon2id/dist/simd.wasm"
        )
    ) {
        return new Response(
            new Uint8Array(),
            {
                status: 503,
                statusText: "Synthetic failure"
            }
        );
    }

    throw new Error(
        `Unexpected fetch: ${url}`
    );
};

const password =
    new TextEncoder().encode("abc");

const salt = Uint8Array.from([
    0x00, 0x01, 0x02, 0x03,
    0x04, 0x05, 0x06, 0x07,
    0x08, 0x09, 0x0A, 0x0B,
    0x0C, 0x0D, 0x0E, 0x0F
]);

try {
    const {
        deriveMasterKey
    } = await import(
        "../../src/PocketVault.Web/Client/security/argon2id-loader.js"
    );

    await assert.rejects(
        () =>
            deriveMasterKey(
                password,
                salt,
                {
                    memoryKiB: 256 * 1024,
                    iterations: 3,
                    parallelism: 4
                }
            ),
        error =>
            error instanceof Error &&
            error.message.includes("HTTP 503")
    );

    assert.equal(
        requestedPaths.some(path =>
            path.endsWith(
                "/security/argon2id/dist/simd.wasm"
            )
        ),
        true,
        "SIMD WASM was not requested."
    );

    assert.equal(
        requestedPaths.some(path =>
            path.endsWith(
                "/security/argon2id/dist/no-simd.wasm"
            )
        ),
        false,
        "Loader silently fell back to non-SIMD WASM."
    );

    console.log(
        "PASS: production Argon2id loader fails closed."
    );
} finally {
    password.fill(0);
    salt.fill(0);
    globalThis.fetch = originalFetch;
}
