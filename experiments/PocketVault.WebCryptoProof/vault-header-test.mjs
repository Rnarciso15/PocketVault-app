// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";

import {
    prepareVaultHeaderForUnlock
} from "../../src/PocketVault.BrowserCore/src/headers/vault-header.js";

const HEADER_AAD =
    "50564843020000000100112233445566778899AABBCCDDEEFF" +
    "01000400000000000300000004000102030405060708090A0B0C0D0E0F01";

const WRAPPED_VAULT_KEY =
    "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
    "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
    "00112233445566778899AABBCCDDEEFF" +
    "404142434445464748494A4B" +
    "2FE745EB383388FB1C4F5557459357C699AB29F575EE6B1176389C0038457C2B" +
    "F744CD077DECC7A248453DBAC0057FF0";

const VAULT_ID =
    "00112233445566778899AABBCCDDEEFF";

const VAULT_KEY_ID =
    "102132435465768798A9BACBDCEDFE0F";

const SALT =
    "000102030405060708090A0B0C0D0E0F";

const hexToBytes = hex =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(value => parseInt(value, 16))
    );

const header = {
    formatVersion: 2,
    schemaVersion: 1,
    vaultId: hexToBytes(VAULT_ID),
    kdfAlgorithm: 1,
    kdfParameters: {
        memoryKiB: 256 * 1024,
        iterations: 3,
        parallelism: 4
    },
    salt: hexToBytes(SALT),
    vaultKeyId: hexToBytes(VAULT_KEY_ID),
    wrappedVaultKey: hexToBytes(WRAPPED_VAULT_KEY)
};

const prepared =
    prepareVaultHeaderForUnlock(header);

assert.deepEqual(
    prepared.additionalAuthenticatedData,
    hexToBytes(HEADER_AAD),
    "browser must reconstruct the exact Desktop PVHC bytes"
);

assert.deepEqual(
    prepared.headerContext.vaultId,
    header.vaultId,
    "PVHC VaultId must match the VaultHeader"
);

assert.equal(
    prepared.headerContext.schemaVersion,
    header.schemaVersion,
    "PVHC schema version must match the VaultHeader"
);

assert.equal(
    prepared.wrappedVaultKeyEnvelope.purpose,
    1,
    "wrapped VEK purpose must be WrappedVaultKey"
);

assert.equal(
    prepared.wrappedVaultKeyEnvelope.bindingVersion,
    1,
    "wrapped VEK binding version must be 1"
);

assert.deepEqual(
    prepared.wrappedVaultKeyEnvelope.keyId,
    header.vaultKeyId,
    "wrapped VEK KeyId must match VaultKeyId"
);

assert.deepEqual(
    prepared.wrappedVaultKeyEnvelope.recordId,
    header.vaultId,
    "wrapped VEK RecordId must match VaultId"
);

assert.deepEqual(
    prepared.wrappedVaultKeyEnvelope.vaultId,
    header.vaultId,
    "wrapped VEK VaultId must match VaultId"
);

console.log(
    "PASS: Desktop VaultHeader is structurally ready for browser KDF."
);

function expectPrepareRejected(name, mutatedHeader, expectedMessage) {
    assert.throws(
        () => prepareVaultHeaderForUnlock(mutatedHeader),
        error =>
            error instanceof Error &&
            error.message.includes(expectedMessage),
        name
    );

    console.log(`PASS prepare reject: ${name}`);
}

{
    const vaultId = header.vaultId.slice();
    vaultId[0] ^= 0xff;

    expectPrepareRejected(
        "header VaultId mismatch",
        {
            ...header,
            vaultId
        },
        "PVLT RecordId does not match"
    );
}

{
    const vaultKeyId = header.vaultKeyId.slice();
    vaultKeyId[0] ^= 0xff;

    expectPrepareRejected(
        "header VaultKeyId mismatch",
        {
            ...header,
            vaultKeyId
        },
        "PVLT KeyId does not match"
    );
}

{
    const wrappedVaultKey = header.wrappedVaultKey.slice();

    // PVLT byte 5 = EnvelopePurpose.
    wrappedVaultKey[5] = 2;

    expectPrepareRejected(
        "wrong wrapped VEK purpose",
        {
            ...header,
            wrappedVaultKey
        },
        "unexpected purpose"
    );
}

{
    const wrappedVaultKey = header.wrappedVaultKey.slice();

    // PVLT bytes 24..27 = binding version, UInt32 big-endian.
    wrappedVaultKey[27] = 2;

    expectPrepareRejected(
        "wrong wrapped VEK binding version",
        {
            ...header,
            wrappedVaultKey
        },
        "unexpected binding version"
    );
}

console.log(
    "PASS: PocketVault vault header preparation is fail-closed."
);