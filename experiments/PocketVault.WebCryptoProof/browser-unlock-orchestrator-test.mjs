// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import fs from "node:fs";
import path from "node:path";
import assert from "node:assert/strict";

const productionPath = path.resolve(
    "../../src/PocketVault.BrowserCore/src/sessions/browser-unlock.js"
);

const source = fs.readFileSync(
    productionPath,
    "utf8"
);

assert.match(
    source,
    /prepareVaultHeaderForUnlock/
);

assert.match(
    source,
    /deriveMasterKey/
);

assert.match(
    source,
    /unwrapVaultKey/
);

assert.match(
    source,
    /new TextEncoder\(\)\.encode\(password\)/
);

assert.match(
    source,
    /passwordBytes\.fill\(0\)/
);

assert.match(
    source,
    /masterKey\.fill\(0\)/
);

const forbidden = [
    "fetch(",
    "XMLHttpRequest",
    "WebSocket",
    "EventSource",
    "localStorage",
    "sessionStorage",
    "indexedDB",
    "console.",
    "document.",
    "window.",
    "Blazor",
    "DotNet"
];

for (const token of forbidden) {
    assert.equal(
        source.includes(token),
        false,
        `Production unlock orchestrator must not contain ${token}`
    );
}

console.log(
    "PASS: browser unlock orchestrator has no server, storage, DOM or logging boundary."
);
const { webcrypto } = await import("node:crypto");
const fsPromises = await import("node:fs/promises");
const { fileURLToPath } = await import("node:url");

if (!globalThis.crypto) {
    globalThis.crypto = webcrypto;
}

const __dirname =
    path.dirname(fileURLToPath(import.meta.url));

const securityRoot =
    path.resolve(
        __dirname,
        "../../src/PocketVault.Web/wwwroot/security"
    );

const originalFetch = globalThis.fetch;

globalThis.fetch = async resource => {
    const url =
        typeof resource === "string"
            ? resource
            : resource.url;

    const prefix = "/security/";

    if (!url.startsWith(prefix)) {
        throw new Error(
            `Unexpected fetch during orchestrator proof: ${url}`
        );
    }

    const relativePath =
        url.slice(prefix.length);

    const bytes =
        await fsPromises.readFile(
            path.join(
                securityRoot,
                relativePath
            )
        );

    return new Response(bytes, {
        status: 200
    });
};

const {
    BrowserUnlockError,
    unlockVaultInBrowser
} = await import(
    "../../src/PocketVault.Web/Client/security/browser-unlock.js"
);

const hexToBytes = hex =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(
            value => parseInt(value, 16)
        )
    );

const WRAPPED_VAULT_KEY =
    "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
    "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
    "00112233445566778899AABBCCDDEEFF" +
    "404142434445464748494A4B" +
    "2FE745EB383388FB1C4F5557459357C699AB29F575EE6B1176389C0038457C2B" +
    "F744CD077DECC7A248453DBAC0057FF0";

const header = {
    formatVersion: 2,
    schemaVersion: 1,
    vaultId: hexToBytes(
        "00112233445566778899AABBCCDDEEFF"
    ),
    kdfAlgorithm: 1,
    kdfParameters: {
        memoryKiB: 256 * 1024,
        iterations: 3,
        parallelism: 4
    },
    salt: hexToBytes(
        "000102030405060708090A0B0C0D0E0F"
    ),
    vaultKeyId: hexToBytes(
        "102132435465768798A9BACBDCEDFE0F"
    ),
    wrappedVaultKey:
        hexToBytes(WRAPPED_VAULT_KEY)
};

const assertGenericUnlockFailure = async action => {
    await assert.rejects(
        action,
        error => {
            assert.equal(
                error instanceof BrowserUnlockError,
                true
            );

            assert.equal(
                error.name,
                "BrowserUnlockError"
            );

            assert.equal(
                error.message,
                "Unable to unlock the vault."
            );

            assert.equal(
                "cause" in error,
                false
            );

            return true;
        }
    );
};

try {
    await assertGenericUnlockFailure(
        () => unlockVaultInBrowser(
            "definitely-wrong-synthetic-password",
            header
        )
    );

    await assertGenericUnlockFailure(
        () => unlockVaultInBrowser(
            "",
            header
        )
    );

    const invalidHeader = {
        ...header,
        formatVersion: 255
    };

    await assertGenericUnlockFailure(
        () => unlockVaultInBrowser(
            "synthetic-password",
            invalidHeader
        )
    );

    console.log(
        "PASS: unlock failures expose one generic browser error."
    );
}
finally {
    header.salt.fill(0);
    header.vaultId.fill(0);
    header.vaultKeyId.fill(0);
    header.wrappedVaultKey.fill(0);

    globalThis.fetch = originalFetch;
}
