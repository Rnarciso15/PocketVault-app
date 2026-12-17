// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createVaultNoteAssociatedData, serializeVaultNotePayload } from "../../src/PocketVault.BrowserCore/src/records/vault-note-encryption.js";
import { decryptVaultEntry } from "../../src/PocketVault.BrowserCore/src/records/vault-entry.js";
import { prepareVaultNoteForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-note-context.js";
import { decodeVaultNotePayload } from "../../src/PocketVault.BrowserCore/src/records/vault-note-payload.js";

const hex = value => Uint8Array.from(value.match(/.{2}/g).map(byte => Number.parseInt(byte, 16)));
const base64 = value => new Uint8Array(Buffer.from(value, "base64"));
const VEK = hex("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
const NONCE = hex("606162636465666768696A6B");
const NOTE_ID = hex("A1B2C3D4E5F60718293A4B5C6D7E8F90");
const HEADER = { vaultId: hex("00112233445566778899AABBCCDDEEFF"), vaultKeyId: hex("102132435465768798A9BACBDCEDFE0F") };
const EXPECTED_AAD = hex("50564C5402090100102132435465768798A9BACBDCEDFE0F00000001A1B2C3D4E5F60718293A4B5C6D7E8F900C100000020000112233445566778899AABBCCDDEEFF");
const EXPECTED_PVLT = base64("UFZMVAIJAQAQITJDVGV2h5ipusvc7f4PAAAAAaGyw9Tl9gcYKTpLXG1+j5AMEAAAAgAAESIzRFVmd4iZqrvM3e7/YGFiY2RlZmdoaWprmbbEz9HqWTTIJlXfJi5HVBcy/TRsPW/4M4qLUbywngkCnh+1QPS1wzpFVXoeeAZuPaVai/Ystg/mf4AXW/l/b50kI2baOOfmWKgdCNkICtbOHWy8TepGwP5Ny6TTt5IwyjPQ7tvHBMYBFKk2hi8ooLiRw8hQPVg5iLo/qUVH0JZ49lUGyHR6BH4oxmKS09eqmEs0shKnvQ154z2i0PKHi8JO2WnxzoeztZgLP5p42woDQsODDUI01mTAbkrcP2PaO115xMyk+C8J8hc48sfiQFtVmxeT8GWX5xsWOZKQYY1BzKL8/6b4pZtbJEb9NT5uTGn59iI1SEr60+oBUXHWRsd10hD6A/dvg4lSx3FyWSVbyomMNa+UG59l/1P2TZnvRQZnA8KL6dfVptaHtGhUpwaqm3rbifyShkYAtwTYB0lJ427spcmV89/EvoDodEDH0vsSTIeH2rNcDI+gXxUwFp+dSII6rEjUYmGoHynx8IulANAINoZxdCmPSVGE1GM2t51DteVAHyG/KgU1kU5BNZT8dOhcgCmQI7qkFtJnmooEb4M4jqkn6WAlbocn8kDPb9i9StD0o7vWuOq8CwA108FrGYe3R82gJr587y6c71zuTQP1w1d6ClOU1AptMqji52dMuNMYnd/4yNfIviBKjVtQ9KG87/o/yaFODaBYEK476OBKkjBB1oOrUmr1ETW5");
const NOTE = Object.freeze({ id: "a1b2c3d4-e5f6-0718-293a-4b5c6d7e8f90", title: "Olá € <>&'\"", content: ["# Markdown", "東京 " + "\\\\", "- [x] synthetic"].join("\n"), category: "Interop", createdUtc: 1700000000000, updatedUtc: 1700000001000 });
function compose(aad, nonce, ciphertextAndTag) { const result = new Uint8Array(aad.length + nonce.length + ciphertextAndTag.length); result.set(aad); result.set(nonce, aad.length); result.set(ciphertextAndTag, aad.length + nonce.length); return result; }
let plaintext; let aad; let encrypted; let pvlt; let decrypted;
try {
    plaintext = serializeVaultNotePayload(NOTE_ID, NOTE);
    assert.equal(plaintext.length, 512);
    assert.equal(new TextDecoder().decode(plaintext).includes("\\u00E1"), true);
    aad = createVaultNoteAssociatedData(HEADER, NOTE_ID, plaintext.length);
    assert.deepEqual(aad, EXPECTED_AAD);
    const key = await crypto.subtle.importKey("raw", VEK, { name: "AES-GCM" }, false, ["encrypt"]);
    encrypted = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: NONCE, additionalData: aad, tagLength: 128 }, key, plaintext));
    pvlt = compose(aad, NONCE, encrypted);
    assert.deepEqual(pvlt, EXPECTED_PVLT);
    decrypted = await decryptVaultEntry(VEK, prepareVaultNoteForDecrypt(HEADER, NOTE_ID, pvlt).envelope);
    const decoded = decodeVaultNotePayload(decrypted, NOTE_ID);
    assert.deepEqual(decoded, Object.freeze({ id: NOTE.id, title: NOTE.title, content: NOTE.content, category: NOTE.category, createdUtc: NOTE.createdUtc, updatedUtc: NOTE.updatedUtc }));
    assert.equal("revision" in decoded, false);
    assert.equal(serializeVaultNotePayload(NOTE_ID, Object.freeze({ ...NOTE, category: null })).length, 512);
    assert.equal(serializeVaultNotePayload(NOTE_ID, Object.freeze({ ...NOTE, title: "A", content: "B", category: null })).length, 512);
    assert.equal(serializeVaultNotePayload(NOTE_ID, Object.freeze({ ...NOTE, content: "x".repeat(700), category: null })).length, 1024);
    for (const action of [() => serializeVaultNotePayload(NOTE_ID, { ...NOTE, revision: 1 }), () => serializeVaultNotePayload(NOTE_ID, { ...NOTE, id: "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee" }), () => serializeVaultNotePayload(NOTE_ID, { ...NOTE, title: "\u0085" }), () => serializeVaultNotePayload(NOTE_ID, { ...NOTE, title: "x".repeat(201) }), () => serializeVaultNotePayload(NOTE_ID, { ...NOTE, content: "x".repeat((256 * 1024) + 1) }), () => serializeVaultNotePayload(NOTE_ID, { ...NOTE, category: "x".repeat(101) }), () => serializeVaultNotePayload(NOTE_ID, { ...NOTE, createdUtc: 1.5 })]) assert.throws(action);
} finally { for (const bytes of [plaintext, aad, encrypted, pvlt, decrypted, VEK, NONCE, NOTE_ID, HEADER.vaultId, HEADER.vaultKeyId, EXPECTED_AAD, EXPECTED_PVLT]) bytes?.fill?.(0); }
const source = await readFile(new URL("../../src/PocketVault.BrowserCore/src/records/vault-note-encryption.js", import.meta.url), "utf8");
for (const forbidden of ["Math.random", "fetch(", "localStorage", "sessionStorage", "indexedDB", "console."]) assert.equal(source.includes(forbidden), false);
console.log("Browser-to-Desktop VaultNote encryption interoperability vector passed.");
