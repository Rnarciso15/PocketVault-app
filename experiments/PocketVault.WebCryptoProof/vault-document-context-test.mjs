// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { prepareVaultEntryForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-entry-context.js";
import { prepareVaultNoteForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-note-context.js";
import { prepareVaultDocumentForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-document-context.js";

const bytes = hex => Uint8Array.from(hex.match(/.{2}/g).map(value => Number.parseInt(value, 16)));
const concat = (...parts) => {
    const total = parts.reduce((sum, part) => sum + part.length, 0);
    const result = new Uint8Array(total);
    let offset = 0;
    for (const part of parts) { result.set(part, offset); offset += part.length; }
    return result;
};

const header = {
    vaultId: bytes("00112233445566778899AABBCCDDEEFF"),
    vaultKeyId: bytes("102132435465768798A9BACBDCEDFE0F")
};
const documentId = bytes("D1E2F3A4B5C67D8E9FA0B1C2D3E4F5A6");

function envelope({ purpose = 0x0c, keyId = header.vaultKeyId, schemaVersion = 1, recordId = documentId, vaultId = header.vaultId, ciphertext = Uint8Array.of(0x00) } = {}) {
    const schemaBytes = new Uint8Array(4);
    new DataView(schemaBytes.buffer).setUint32(0, schemaVersion, false);
    const cipherLenBytes = new Uint8Array(4);
    new DataView(cipherLenBytes.buffer).setUint32(0, ciphertext.length, false);
    const nonce = bytes("505152535455565758595A5B");
    const tag = new Uint8Array(16);
    return concat(
        Uint8Array.of(0x50, 0x56, 0x4c, 0x54, 2, purpose, 1, 0),
        keyId,
        schemaBytes,
        recordId,
        Uint8Array.of(12, 16),
        cipherLenBytes,
        vaultId,
        nonce,
        ciphertext,
        tag
    );
}

// Structurally valid PVLT with VaultDocumentMetadata purpose (12), binding v1 and matching IDs.
const documentEnvelope = envelope();
const entryEnvelope = envelope({ purpose: 2 });
const noteEnvelope = envelope({ purpose: 9 });

try {
    assert.equal(prepareVaultDocumentForDecrypt(header, documentId, documentEnvelope).envelope.purpose, 12);
    assert.throws(() => prepareVaultDocumentForDecrypt(header, documentId, entryEnvelope));
    assert.throws(() => prepareVaultDocumentForDecrypt(header, documentId, noteEnvelope));
    assert.throws(() => prepareVaultEntryForDecrypt(header, documentId, documentEnvelope));
    assert.throws(() => prepareVaultNoteForDecrypt(header, documentId, documentEnvelope));

    const wrongId = documentId.slice();
    wrongId[0] ^= 1;
    assert.throws(() => prepareVaultDocumentForDecrypt(header, wrongId, documentEnvelope));
    wrongId.fill(0);

    const wrongVault = { ...header, vaultId: header.vaultId.slice() };
    wrongVault.vaultId[0] ^= 1;
    assert.throws(() => prepareVaultDocumentForDecrypt(wrongVault, documentId, documentEnvelope));
    wrongVault.vaultId.fill(0);

    const wrongKey = { ...header, vaultKeyId: header.vaultKeyId.slice() };
    wrongKey.vaultKeyId[0] ^= 1;
    assert.throws(() => prepareVaultDocumentForDecrypt(wrongKey, documentId, documentEnvelope));
    wrongKey.vaultKeyId.fill(0);

    const wrongBinding = documentEnvelope.slice();
    wrongBinding[27] = 2;
    assert.throws(() => prepareVaultDocumentForDecrypt(header, documentId, wrongBinding));
    wrongBinding.fill(0);

    const tampered = documentEnvelope.slice();
    tampered[tampered.length - 1] ^= 1;
    // Authentication is exercised by the frozen vector test; parser/context must still bind the
    // authenticated fields before Web Crypto is invoked.
    assert.equal(prepareVaultDocumentForDecrypt(header, documentId, tampered).envelope.purpose, 12);
    tampered.fill(0);
} finally {
    header.vaultId.fill(0);
    header.vaultKeyId.fill(0);
    documentId.fill(0);
    documentEnvelope.fill(0);
    entryEnvelope.fill(0);
    noteEnvelope.fill(0);
}

console.log("VaultDocument context tests passed.");
