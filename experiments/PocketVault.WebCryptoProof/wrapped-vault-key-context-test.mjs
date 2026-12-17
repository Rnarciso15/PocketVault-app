// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";

import {
    EnvelopePurpose,
    parseEnvelope
} from "../../src/PocketVault.BrowserCore/src/envelopes/envelope.js";

import {
    parseVaultHeaderContext
} from "../../src/PocketVault.BrowserCore/src/headers/vault-header-context.js";

import {
    validateWrappedVaultKeyContext
} from "../../src/PocketVault.BrowserCore/src/keys/wrapped-vault-key-context.js";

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

const hexToBytes = hex =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(value => parseInt(value, 16))
    );

function cloneIdentifier(bytes) {
    return bytes.slice();
}

function expectRejected(name, action, expectedMessage) {
    assert.throws(
        action,
        error =>
            error instanceof Error &&
            error.message.includes(expectedMessage),
        name
    );

    console.log(`PASS reject: ${name}`);
}

const headerContext =
    parseVaultHeaderContext(hexToBytes(HEADER_AAD));

const envelope =
    parseEnvelope(
        hexToBytes(WRAPPED_VAULT_KEY),
        {
            purpose: EnvelopePurpose.WrappedVaultKey,
            bindingVersion: 1
        }
    );

const headerIdentity = {
    vaultId: hexToBytes(VAULT_ID),
    vaultKeyId: hexToBytes(VAULT_KEY_ID)
};

assert.equal(
    validateWrappedVaultKeyContext(
        headerIdentity,
        headerContext,
        envelope
    ),
    true
);

console.log("PASS valid Desktop wrapped vault key context");

expectRejected(
    "header VaultId mismatch",
    () => {
        const vaultId = cloneIdentifier(headerIdentity.vaultId);
        vaultId[0] ^= 0xff;

        validateWrappedVaultKeyContext(
            {
                vaultId,
                vaultKeyId: headerIdentity.vaultKeyId
            },
            headerContext,
            envelope
        );
    },
    "PVHC VaultId does not match"
);

expectRejected(
    "header VaultKeyId mismatch",
    () => {
        const vaultKeyId =
            cloneIdentifier(headerIdentity.vaultKeyId);

        vaultKeyId[0] ^= 0xff;

        validateWrappedVaultKeyContext(
            {
                vaultId: headerIdentity.vaultId,
                vaultKeyId
            },
            headerContext,
            envelope
        );
    },
    "PVLT KeyId does not match"
);

expectRejected(
    "PVHC VaultId mismatch",
    () => {
        const vaultId = cloneIdentifier(headerContext.vaultId);
        vaultId[0] ^= 0xff;

        validateWrappedVaultKeyContext(
            headerIdentity,
            {
                ...headerContext,
                vaultId
            },
            envelope
        );
    },
    "PVHC VaultId does not match"
);

expectRejected(
    "PVLT KeyId mismatch",
    () => {
        const keyId = cloneIdentifier(envelope.keyId);
        keyId[0] ^= 0xff;

        validateWrappedVaultKeyContext(
            headerIdentity,
            headerContext,
            {
                ...envelope,
                keyId
            }
        );
    },
    "PVLT KeyId does not match"
);

expectRejected(
    "PVLT RecordId mismatch",
    () => {
        const recordId = cloneIdentifier(envelope.recordId);
        recordId[0] ^= 0xff;

        validateWrappedVaultKeyContext(
            headerIdentity,
            headerContext,
            {
                ...envelope,
                recordId
            }
        );
    },
    "PVLT RecordId does not match"
);

expectRejected(
    "PVLT VaultId mismatch",
    () => {
        const vaultId = cloneIdentifier(envelope.vaultId);
        vaultId[0] ^= 0xff;

        validateWrappedVaultKeyContext(
            headerIdentity,
            headerContext,
            {
                ...envelope,
                vaultId
            }
        );
    },
    "PVLT VaultId does not match"
);

expectRejected(
    "empty header VaultId",
    () => {
        validateWrappedVaultKeyContext(
            {
                vaultId: new Uint8Array(16),
                vaultKeyId: headerIdentity.vaultKeyId
            },
            headerContext,
            envelope
        );
    },
    "VaultId is empty"
);

expectRejected(
    "empty header VaultKeyId",
    () => {
        validateWrappedVaultKeyContext(
            {
                vaultId: headerIdentity.vaultId,
                vaultKeyId: new Uint8Array(16)
            },
            headerContext,
            envelope
        );
    },
    "VaultKeyId is empty"
);

expectRejected(
    "empty PVLT KeyId",
    () => {
        validateWrappedVaultKeyContext(
            headerIdentity,
            headerContext,
            {
                ...envelope,
                keyId: new Uint8Array(16)
            }
        );
    },
    "PVLT KeyId is empty"
);

expectRejected(
    "empty PVLT RecordId",
    () => {
        validateWrappedVaultKeyContext(
            headerIdentity,
            headerContext,
            {
                ...envelope,
                recordId: new Uint8Array(16)
            }
        );
    },
    "PVLT RecordId is empty"
);

expectRejected(
    "empty PVLT VaultId",
    () => {
        validateWrappedVaultKeyContext(
            headerIdentity,
            headerContext,
            {
                ...envelope,
                vaultId: new Uint8Array(16)
            }
        );
    },
    "PVLT VaultId is empty"
);

console.log("");
console.log(
    "PASS: PocketVault wrapped vault key context is fail-closed."
);