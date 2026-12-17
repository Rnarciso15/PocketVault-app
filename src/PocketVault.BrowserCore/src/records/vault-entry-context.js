// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    EnvelopePurpose,
    parseEnvelope
} from "../envelopes/envelope.js";

const IDENTIFIER_SIZE = 16;
const VAULT_ENTRY_BINDING_VERSION = 1;

function requireIdentifier(value, name) {
    if (!(value instanceof Uint8Array)) {
        throw new TypeError(
            `${name} must be a Uint8Array.`
        );
    }

    if (value.length !== IDENTIFIER_SIZE) {
        throw new TypeError(
            `${name} must be exactly ${IDENTIFIER_SIZE} bytes.`
        );
    }

    let nonZero = false;

    for (const byte of value) {
        if (byte !== 0) {
            nonZero = true;
            break;
        }
    }

    if (!nonZero) {
        throw new TypeError(
            `${name} must not be empty.`
        );
    }
}

function identifiersEqual(left, right) {
    if (left.length !== right.length) {
        return false;
    }

    let difference = 0;

    for (let index = 0; index < left.length; index++) {
        difference |= left[index] ^ right[index];
    }

    return difference === 0;
}

export function prepareVaultEntryForDecrypt(
    header,
    expectedEntryId,
    serializedEnvelope
) {
    if (header === null || typeof header !== "object") {
        throw new TypeError(
            "PocketVault vault header is required."
        );
    }

    requireIdentifier(
        header.vaultId,
        "PocketVault VaultId"
    );

    requireIdentifier(
        header.vaultKeyId,
        "PocketVault VaultKeyId"
    );

    requireIdentifier(
        expectedEntryId,
        "PocketVault EntryId"
    );

    if (!(serializedEnvelope instanceof Uint8Array)) {
        throw new TypeError(
            "PocketVault serialized vault entry envelope must be a Uint8Array."
        );
    }

    const envelope = parseEnvelope(
        serializedEnvelope,
        {
            purpose: EnvelopePurpose.VaultEntry,
            bindingVersion:
                VAULT_ENTRY_BINDING_VERSION
        }
    );

    requireIdentifier(
        envelope.keyId,
        "Vault entry KeyId"
    );

    requireIdentifier(
        envelope.recordId,
        "Vault entry RecordId"
    );

    requireIdentifier(
        envelope.vaultId,
        "Vault entry VaultId"
    );

    if (!identifiersEqual(
        envelope.keyId,
        header.vaultKeyId
    )) {
        throw new Error(
            "Vault entry KeyId does not match the vault header."
        );
    }

    if (!identifiersEqual(
        envelope.vaultId,
        header.vaultId
    )) {
        throw new Error(
            "Vault entry VaultId does not match the vault header."
        );
    }

    if (!identifiersEqual(
        envelope.recordId,
        expectedEntryId
    )) {
        throw new Error(
            "Vault entry RecordId does not match the expected entry."
        );
    }

    return Object.freeze({
        envelope
    });
}
