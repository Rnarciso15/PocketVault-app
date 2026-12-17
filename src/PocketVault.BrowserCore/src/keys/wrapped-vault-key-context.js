// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const IDENTIFIER_SIZE = 16;

function fail(message) {
    throw new Error(
        `Invalid PocketVault wrapped vault key context: ${message}`
    );
}

function requireIdentifier(value, name) {
    if (!(value instanceof Uint8Array)) {
        throw new TypeError(`${name} must be a Uint8Array.`);
    }

    if (value.length !== IDENTIFIER_SIZE) {
        throw new TypeError(`${name} must be exactly ${IDENTIFIER_SIZE} bytes.`);
    }

    if (value.every(byte => byte === 0)) {
        fail(`${name} is empty`);
    }
}

function bytesEqual(left, right) {
    if (left.length !== right.length) {
        return false;
    }

    for (let i = 0; i < left.length; i++) {
        if (left[i] !== right[i]) {
            return false;
        }
    }

    return true;
}

export function validateWrappedVaultKeyContext(
    headerIdentity,
    headerContext,
    envelope
) {
    if (
        headerIdentity === null ||
        typeof headerIdentity !== "object"
    ) {
        throw new TypeError(
            "PocketVault vault header identity is required."
        );
    }

    if (
        headerContext === null ||
        typeof headerContext !== "object"
    ) {
        throw new TypeError(
            "PocketVault parsed vault header context is required."
        );
    }

    if (
        envelope === null ||
        typeof envelope !== "object"
    ) {
        throw new TypeError(
            "PocketVault parsed wrapped vault key envelope is required."
        );
    }

    requireIdentifier(headerIdentity.vaultId, "VaultId");
    requireIdentifier(headerIdentity.vaultKeyId, "VaultKeyId");
    requireIdentifier(headerContext.vaultId, "PVHC VaultId");
    requireIdentifier(envelope.keyId, "PVLT KeyId");
    requireIdentifier(envelope.recordId, "PVLT RecordId");
    requireIdentifier(envelope.vaultId, "PVLT VaultId");

    if (!bytesEqual(headerContext.vaultId, headerIdentity.vaultId)) {
        fail("PVHC VaultId does not match the vault header");
    }

    if (!bytesEqual(envelope.keyId, headerIdentity.vaultKeyId)) {
        fail("PVLT KeyId does not match the vault header");
    }

    if (!bytesEqual(envelope.recordId, headerIdentity.vaultId)) {
        fail("PVLT RecordId does not match the vault header");
    }

    if (!bytesEqual(envelope.vaultId, headerIdentity.vaultId)) {
        fail("PVLT VaultId does not match the vault header");
    }

    return true;
}