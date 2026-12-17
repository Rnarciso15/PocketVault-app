// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import {
    createVaultHeaderContext,
    parseVaultHeaderContext,
    validateVaultHeader
} from "../../src/PocketVault.BrowserCore/src/headers/vault-header-context.js";

const HEADER_AAD =
    "50564843020000000100112233445566778899AABBCCDDEEFF" +
    "01000400000000000300000004000102030405060708090A0B0C0D0E0F01";

const hexToBytes = (hex) =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(value => parseInt(value, 16))
    );

function writeInt32BE(bytes, offset, value) {
    new DataView(
        bytes.buffer,
        bytes.byteOffset + offset,
        4
    ).setInt32(0, value, false);
}

function writeUint32BE(bytes, offset, value) {
    new DataView(
        bytes.buffer,
        bytes.byteOffset + offset,
        4
    ).setUint32(0, value, false);
}

function expectRejected(name, mutate, expectedMessage) {
    const bytes = hexToBytes(HEADER_AAD);
    mutate(bytes);

    assert.throws(
        () => parseVaultHeaderContext(bytes),
        error =>
            error instanceof Error &&
            error.message.includes(expectedMessage),
        name
    );

    console.log(`PASS reject: ${name}`);
}

function expectCreateRejected(name, header, expectedMessage) {
    assert.throws(
        () => createVaultHeaderContext(header),
        error =>
            error instanceof Error &&
            error.message.includes(expectedMessage),
        name
    );

    console.log(`PASS create reject: ${name}`);
}

function expectHeaderRejected(name, header, expectedMessage) {
    assert.throws(
        () => validateVaultHeader(header),
        error =>
            error instanceof Error &&
            error.message.includes(expectedMessage),
        name
    );

    console.log(`PASS header reject: ${name}`);
}

const valid = hexToBytes(HEADER_AAD);

const syntheticHeader = {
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
    )
};

const fullHeader = {
    ...syntheticHeader,
    vaultKeyId: hexToBytes(
        "102132435465768798A9BACBDCEDFE0F"
    ),
    wrappedVaultKey: new Uint8Array([1])
};

assert.equal(
    validateVaultHeader(fullHeader),
    true,
    "complete synthetic VaultHeader must be valid"
);

console.log(
    "PASS header: complete synthetic VaultHeader"
);

expectHeaderRejected(
    "VaultKeyId is not Uint8Array",
    {
        ...fullHeader,
        vaultKeyId: "not-bytes"
    },
    "Uint8Array"
);

expectHeaderRejected(
    "wrong VaultKeyId length",
    {
        ...fullHeader,
        vaultKeyId: new Uint8Array(15)
    },
    "vault key identifier must be exactly 16 bytes"
);

expectHeaderRejected(
    "empty VaultKeyId",
    {
        ...fullHeader,
        vaultKeyId: new Uint8Array(16)
    },
    "vault key identifier is empty"
);

expectHeaderRejected(
    "WrappedVaultKey is not Uint8Array",
    {
        ...fullHeader,
        wrappedVaultKey: "not-bytes"
    },
    "Uint8Array"
);

expectHeaderRejected(
    "empty WrappedVaultKey",
    {
        ...fullHeader,
        wrappedVaultKey: new Uint8Array(0)
    },
    "wrapped vault key is empty"
);

const createdContext =
    createVaultHeaderContext(syntheticHeader);

assert.equal(
    createdContext.length,
    55,
    "PVHC must be exactly 55 bytes"
);

assert.deepEqual(
    createdContext,
    valid,
    "Browser PVHC must match the Desktop bytes exactly"
);

console.log(
    "PASS create: browser PVHC exactly matches Desktop vector"
);

expectCreateRejected(
    "unsupported format version",
    {
        ...syntheticHeader,
        formatVersion: 3
    },
    "unsupported format version"
);

expectCreateRejected(
    "schema below minimum",
    {
        ...syntheticHeader,
        schemaVersion: 0
    },
    "unsupported schema version"
);

expectCreateRejected(
    "schema above supported",
    {
        ...syntheticHeader,
        schemaVersion: 3
    },
    "unsupported schema version"
);

expectCreateRejected(
    "empty vault identifier",
    {
        ...syntheticHeader,
        vaultId: new Uint8Array(16)
    },
    "vault identifier is empty"
);

expectCreateRejected(
    "unsupported KDF",
    {
        ...syntheticHeader,
        kdfAlgorithm: 2
    },
    "unsupported KDF algorithm"
);

expectCreateRejected(
    "memory below minimum",
    {
        ...syntheticHeader,
        kdfParameters: {
            ...syntheticHeader.kdfParameters,
            memoryKiB: (64 * 1024) - 1
        }
    },
    "KDF memory cost"
);

expectCreateRejected(
    "iterations above maximum",
    {
        ...syntheticHeader,
        kdfParameters: {
            ...syntheticHeader.kdfParameters,
            iterations: 11
        }
    },
    "KDF iteration count"
);

expectCreateRejected(
    "parallelism above maximum",
    {
        ...syntheticHeader,
        kdfParameters: {
            ...syntheticHeader.kdfParameters,
            parallelism: 17
        }
    },
    "KDF parallelism"
);

expectCreateRejected(
    "wrong salt length",
    {
        ...syntheticHeader,
        salt: new Uint8Array(15)
    },
    "salt must be exactly 16 bytes"
);

assert.equal(valid.length, 55);

const parsed = parseVaultHeaderContext(valid);

assert.equal(parsed.formatVersion, 2);
assert.equal(parsed.schemaVersion, 1);
assert.equal(parsed.kdfAlgorithm, 1);

assert.equal(parsed.kdfParameters.memoryKiB, 256 * 1024);
assert.equal(parsed.kdfParameters.iterations, 3);
assert.equal(parsed.kdfParameters.parallelism, 4);

assert.deepEqual(
    parsed.vaultId,
    hexToBytes("00112233445566778899AABBCCDDEEFF")
);

assert.deepEqual(
    parsed.salt,
    hexToBytes("000102030405060708090A0B0C0D0E0F")
);

assert.equal(parsed.purpose, 1);

console.log("PASS valid Desktop PVHC vector");

const truncated = valid.slice(0, 54);

assert.throws(
    () => parseVaultHeaderContext(truncated),
    /length must be exactly 55 bytes/
);

console.log("PASS reject: truncated context");

const trailing = new Uint8Array(56);
trailing.set(valid);

assert.throws(
    () => parseVaultHeaderContext(trailing),
    /length must be exactly 55 bytes/
);

console.log("PASS reject: trailing data");

expectRejected(
    "wrong magic",
    bytes => { bytes[0] ^= 0xff; },
    "magic is not PVHC"
);

expectRejected(
    "unsupported format version",
    bytes => { bytes[4] = 3; },
    "unsupported format version"
);

expectRejected(
    "schema below minimum",
    bytes => writeUint32BE(bytes, 5, 0),
    "unsupported schema version"
);

expectRejected(
    "schema above supported",
    bytes => writeUint32BE(bytes, 5, 3),
    "newer than supported"
);

expectRejected(
    "empty vault identifier",
    bytes => { bytes.fill(0, 9, 25); },
    "vault identifier is empty"
);

expectRejected(
    "unsupported KDF",
    bytes => { bytes[25] = 2; },
    "unsupported KDF algorithm"
);

expectRejected(
    "memory below minimum",
    bytes => writeInt32BE(bytes, 26, (64 * 1024) - 1),
    "memory cost is outside"
);

expectRejected(
    "memory above maximum",
    bytes => writeInt32BE(bytes, 26, (1024 * 1024) + 1),
    "memory cost is outside"
);

expectRejected(
    "iterations below minimum",
    bytes => writeInt32BE(bytes, 30, 0),
    "iteration count is outside"
);

expectRejected(
    "iterations above maximum",
    bytes => writeInt32BE(bytes, 30, 11),
    "iteration count is outside"
);

expectRejected(
    "parallelism below minimum",
    bytes => writeInt32BE(bytes, 34, 0),
    "parallelism is outside"
);

expectRejected(
    "parallelism above maximum",
    bytes => writeInt32BE(bytes, 34, 17),
    "parallelism is outside"
);

expectRejected(
    "wrong purpose",
    bytes => { bytes[54] = 2; },
    "unexpected purpose"
);

console.log("");
console.log("PASS: PocketVault PVHC parser is fail-closed.");