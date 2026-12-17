// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { webcrypto } from "node:crypto";
import { parseEnvelope, EnvelopePurpose } from "../../src/PocketVault.BrowserCore/src/envelopes/envelope.js";
import { decryptVaultEntry } from "../../src/PocketVault.BrowserCore/src/records/vault-entry.js";
import { prepareVaultNoteForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-note-context.js";
import { prepareVaultEntryForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-entry-context.js";
import { decodeVaultNotePayload } from "../../src/PocketVault.BrowserCore/src/records/vault-note-payload.js";

if (!globalThis.crypto) { globalThis.crypto = webcrypto; }
const bytes = hex => Uint8Array.from(hex.match(/.{2}/g).map(value => Number.parseInt(value, 16)));
const VEK = "202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F";
const NOTE =
    "50564C5402090100102132435465768798A9BACBDCEDFE0F00000001A1B2C3D4E5F60718293A4B5C6D7E8F900C100000020000112233445566778899AABBCCDDEEFF" +
    "606162636465666768696A6B" +
    "99B6C4CFD1EA5934C82655DF262E47541732FD346C3D6FF8338A8B51BCB09E09029E1FB540F4B5C33A45557A1E78066E3DA55A8BF62CBB11D57DC3426CE8315C9C73334EF76CDEE107E84B39E41F538A942C49EB51F81799CC4C9EFA95A2F467D923B1A5979F4EC01A13BE0FB43556C6F4FF82F75A2B5C2A89ED379C536FD0D22AE34878DE214B205A67E847ECB5A98DDB1F0AB820F7EC5835F427A2C5EF81CDBB18D92ABF9AD7ECF7D119358801854E560080D15A1E72D462C06B6BCD381494694873C5CBA4F82F09F31738F2DBF0001613CC5DD5B131D2A36E427A908A709A51DCB2ECEFB6E8B48B4B344AFF657F2A4E73FBF62235484AFAD3EA015171D646C775D210FA03F76F838952C7717259255BCA898C35AF941B9F65FF53F64D99EF45066703C28BE9D7D5A6D687B46854A706AA9B7ADB89FC92864600B704D8074949E36EECA5C995F3DFC4BE80E87440C7D2FB124C8787DAB35C0C8FA05F1530169F9D48823AAC48D46261A81F29F1F08BA500D00836867174298F495184D46336B79D43B5E5401F21BF2A0535914E413594FC74E85C80299023BAA416D2679A8A046F83388EA927E960256E8727F240CF6FD8BD4AD0F4A3BBD6B8EABC0B0035D3C16B1987B747CDA026BE7CEF2E9CEF5CEE4D03F5C3577A0A5394D40A6D32A8E2E7674CB8D3189DDFF8C8D7C8BE204A8D5B50F4A1BCEFFA3FC9A14E0DA05810AE" +
    "FF635C936F9E2CCAAEE14AABD6DC91B2";

const header = {
    vaultId: bytes("00112233445566778899AABBCCDDEEFF"),
    vaultKeyId: bytes("102132435465768798A9BACBDCEDFE0F")
};
const noteId = bytes("A1B2C3D4E5F60718293A4B5C6D7E8F90");
const key = bytes(VEK);
let plaintext = null;

try {
    const serialized = bytes(NOTE);
    const prepared = prepareVaultNoteForDecrypt(header, noteId, serialized);
    assert.equal(prepared.envelope.purpose, EnvelopePurpose.VaultNote);
    assert.equal(prepared.envelope.bindingVersion, 1);
    assert.equal(prepared.envelope.ciphertext.length, 512);
    plaintext = await decryptVaultEntry(key, prepared.envelope);
    const note = decodeVaultNotePayload(plaintext, noteId);
    assert.equal(note.id, "a1b2c3d4-e5f6-0718-293a-4b5c6d7e8f90");
    assert.equal(note.title, "Browser note interoperability");
    assert.equal(note.category, "Interop");
    assert.equal(note.createdUtc, 1700000000000);
    assert.equal(note.updatedUtc, 1700000001000);
    assert.equal("revision" in note, false);

    assert.throws(() => prepareVaultEntryForDecrypt(header, noteId, serialized));
    const wrongNoteId = noteId.slice();
    wrongNoteId[0] ^= 1;
    assert.throws(() => prepareVaultNoteForDecrypt(header, wrongNoteId, serialized));
    wrongNoteId.fill(0);
    const wrongVaultId = { ...header, vaultId: header.vaultId.slice() };
    wrongVaultId.vaultId[0] ^= 1;
    assert.throws(() => prepareVaultNoteForDecrypt(wrongVaultId, noteId, serialized));
    wrongVaultId.vaultId.fill(0);
    const wrongKeyId = { ...header, vaultKeyId: header.vaultKeyId.slice() };
    wrongKeyId.vaultKeyId[0] ^= 1;
    assert.throws(() => prepareVaultNoteForDecrypt(wrongKeyId, noteId, serialized));
    wrongKeyId.vaultKeyId.fill(0);

    const tampered = serialized.slice();
    tampered[100] ^= 1;
    const tamperedEnvelope = parseEnvelope(tampered, { purpose: EnvelopePurpose.VaultNote, bindingVersion: 1 });
    await assert.rejects(() => decryptVaultEntry(key, tamperedEnvelope));
    tampered.fill(0);

    const entryPurpose = serialized.slice();
    entryPurpose[5] = EnvelopePurpose.VaultEntry;
    assert.throws(() => prepareVaultNoteForDecrypt(header, noteId, entryPurpose));
    entryPurpose.fill(0);
    serialized.fill(0);
} finally {
    if (plaintext instanceof Uint8Array) { plaintext.fill(0); }
    key.fill(0);
    noteId.fill(0);
    header.vaultId.fill(0);
    header.vaultKeyId.fill(0);
}

console.log("Frozen Desktop VaultNote interoperability vector passed.");
