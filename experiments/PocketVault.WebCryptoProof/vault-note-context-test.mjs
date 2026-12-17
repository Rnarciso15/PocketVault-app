// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { prepareVaultEntryForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-entry-context.js";
import { prepareVaultNoteForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-note-context.js";

const bytes = hex => Uint8Array.from(hex.match(/.{2}/g).map(value => Number.parseInt(value, 16)));
const header = {
    vaultId: bytes("00112233445566778899AABBCCDDEEFF"),
    vaultKeyId: bytes("102132435465768798A9BACBDCEDFE0F")
};
const noteId = bytes("112233445566778899AABBCCDDEEFF00");

// Structurally valid PVLT with VaultNote purpose, binding v1 and matching IDs.
const noteEnvelope = bytes(
    "50564C5402090100102132435465768798A9BACBDCEDFE0F" +
    "00000001112233445566778899AABBCCDDEEFF000C1000000001" +
    "00112233445566778899AABBCCDDEEFF" +
    "505152535455565758595A5B00" +
    "00000000000000000000000000000000"
);
const entryEnvelope = noteEnvelope.slice();
entryEnvelope[5] = 2;

try {
    assert.equal(prepareVaultNoteForDecrypt(header, noteId, noteEnvelope).envelope.purpose, 9);
    assert.throws(() => prepareVaultNoteForDecrypt(header, noteId, entryEnvelope));
    assert.throws(() => prepareVaultEntryForDecrypt(header, noteId, noteEnvelope));

    const wrongId = noteId.slice();
    wrongId[0] ^= 1;
    assert.throws(() => prepareVaultNoteForDecrypt(header, wrongId, noteEnvelope));
    wrongId.fill(0);

    const wrongVault = { ...header, vaultId: header.vaultId.slice() };
    wrongVault.vaultId[0] ^= 1;
    assert.throws(() => prepareVaultNoteForDecrypt(wrongVault, noteId, noteEnvelope));
    wrongVault.vaultId.fill(0);

    const wrongKey = { ...header, vaultKeyId: header.vaultKeyId.slice() };
    wrongKey.vaultKeyId[0] ^= 1;
    assert.throws(() => prepareVaultNoteForDecrypt(wrongKey, noteId, noteEnvelope));
    wrongKey.vaultKeyId.fill(0);

    const wrongBinding = noteEnvelope.slice();
    wrongBinding[27] = 2;
    assert.throws(() => prepareVaultNoteForDecrypt(header, noteId, wrongBinding));
    wrongBinding.fill(0);

    const tampered = noteEnvelope.slice();
    tampered[tampered.length - 1] ^= 1;
    // Authentication is exercised by the frozen vector test; parser/context must
    // still bind the authenticated fields before Web Crypto is invoked.
    assert.equal(prepareVaultNoteForDecrypt(header, noteId, tampered).envelope.purpose, 9);
    tampered.fill(0);
} finally {
    header.vaultId.fill(0);
    header.vaultKeyId.fill(0);
    noteId.fill(0);
    noteEnvelope.fill(0);
    entryEnvelope.fill(0);
}

console.log("VaultNote context tests passed.");
