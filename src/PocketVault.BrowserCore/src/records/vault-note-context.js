// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    EnvelopePurpose,
    parseEnvelope
} from "../envelopes/envelope.js";

const IDENTIFIER_SIZE = 16;
const VAULT_NOTE_BINDING_VERSION = 1;

function requireIdentifier(value, name) {
    if (!(value instanceof Uint8Array) || value.length !== IDENTIFIER_SIZE) {
        throw new TypeError(`${name} must be exactly ${IDENTIFIER_SIZE} bytes.`);
    }

    if (value.every(byte => byte === 0)) {
        throw new TypeError(`${name} must not be empty.`);
    }
}

function identifiersEqual(left, right) {
    if (left.length !== right.length) { return false; }
    let difference = 0;
    for (let index = 0; index < left.length; index++) {
        difference |= left[index] ^ right[index];
    }

    return difference === 0;
}

// This is deliberately type-specific. The authenticated VaultNote purpose and
// NoteId prevent a VaultEntry envelope from crossing the note boundary.
export function prepareVaultNoteForDecrypt(header, expectedNoteId, serializedEnvelope) {
    if (header === null || typeof header !== "object") {
        throw new TypeError("PocketVault vault header is required.");
    }

    requireIdentifier(header.vaultId, "PocketVault VaultId");
    requireIdentifier(header.vaultKeyId, "PocketVault VaultKeyId");
    requireIdentifier(expectedNoteId, "PocketVault NoteId");
    if (!(serializedEnvelope instanceof Uint8Array)) {
        throw new TypeError("PocketVault serialized vault note envelope must be a Uint8Array.");
    }

    const envelope = parseEnvelope(serializedEnvelope, {
        purpose: EnvelopePurpose.VaultNote,
        bindingVersion: VAULT_NOTE_BINDING_VERSION
    });

    requireIdentifier(envelope.keyId, "Vault note KeyId");
    requireIdentifier(envelope.recordId, "Vault note RecordId");
    requireIdentifier(envelope.vaultId, "Vault note VaultId");
    if (!identifiersEqual(envelope.keyId, header.vaultKeyId) ||
        !identifiersEqual(envelope.vaultId, header.vaultId) ||
        !identifiersEqual(envelope.recordId, expectedNoteId)) {
        throw new Error("Vault note identity context does not match.");
    }

    return Object.freeze({ envelope });
}
