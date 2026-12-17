// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    EnvelopePurpose,
    parseEnvelope
} from "../envelopes/envelope.js";

const IDENTIFIER_SIZE = 16;
const VAULT_DOCUMENT_BINDING_VERSION = 1;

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

// This is deliberately type-specific, the same way vault-entry-context.js and vault-note-context.js
// are: the authenticated VaultDocumentMetadata purpose and DocumentId prevent an entry or note
// envelope from crossing the document boundary, and prevent a document's own content header/chunk
// envelopes (different purposes again) from being read back as its metadata record.
export function prepareVaultDocumentForDecrypt(header, expectedDocumentId, serializedEnvelope) {
    if (header === null || typeof header !== "object") {
        throw new TypeError("PocketVault vault header is required.");
    }

    requireIdentifier(header.vaultId, "PocketVault VaultId");
    requireIdentifier(header.vaultKeyId, "PocketVault VaultKeyId");
    requireIdentifier(expectedDocumentId, "PocketVault DocumentId");
    if (!(serializedEnvelope instanceof Uint8Array)) {
        throw new TypeError("PocketVault serialized vault document envelope must be a Uint8Array.");
    }

    const envelope = parseEnvelope(serializedEnvelope, {
        purpose: EnvelopePurpose.VaultDocumentMetadata,
        bindingVersion: VAULT_DOCUMENT_BINDING_VERSION
    });

    requireIdentifier(envelope.keyId, "Vault document KeyId");
    requireIdentifier(envelope.recordId, "Vault document RecordId");
    requireIdentifier(envelope.vaultId, "Vault document VaultId");
    if (!identifiersEqual(envelope.keyId, header.vaultKeyId) ||
        !identifiersEqual(envelope.vaultId, header.vaultId) ||
        !identifiersEqual(envelope.recordId, expectedDocumentId)) {
        throw new Error("Vault document identity context does not match.");
    }

    return Object.freeze({ envelope });
}
