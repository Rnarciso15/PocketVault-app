// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createVaultEntryAssociatedData, serializeVaultEntryPayload } from "../../src/PocketVault.BrowserCore/src/records/vault-entry-encryption.js";
import { decryptVaultEntry } from "../../src/PocketVault.BrowserCore/src/records/vault-entry.js";
import { prepareVaultEntryForDecrypt } from "../../src/PocketVault.BrowserCore/src/records/vault-entry-context.js";
import { decodeVaultEntryPayload } from "../../src/PocketVault.BrowserCore/src/records/vault-entry-payload.js";

const hex = value => Uint8Array.from(value.match(/.{2}/g).map(byte => Number.parseInt(byte, 16)));
const base64 = value => new Uint8Array(Buffer.from(value, "base64"));
const VEK = hex("202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F");
const NONCE = hex("606162636465666768696A6B");
const ENTRY_ID = hex("B2C3D4E5F6071829384A5B6C7D8E9F01");
const HEADER = { vaultId: hex("00112233445566778899AABBCCDDEEFF"), vaultKeyId: hex("102132435465768798A9BACBDCEDFE0F") };
const EXPECTED_AAD = hex("50564C5402020100102132435465768798A9BACBDCEDFE0F00000001B2C3D4E5F6071829384A5B6C7D8E9F010C100000020000112233445566778899AABBCCDDEEFF");
const EXPECTED_PVLT = base64("UFZMVAICAQAQITJDVGV2h5ipusvc7f4PAAAAAbLD1OX2BxgpOEpbbH2OnwEMEAAAAgAAESIzRFVmd4iZqrvM3e7/YGFiY2RlZmdoaWprmbbEz9HqWTfLJ1TYIS9GVBQxqzVsPGD7MoqKULuwnggCnR+0QPu1wjpMVHoeeBxmJKwdk+5PjQ/beZBwcbo0QJh3cEK5RM6jWKttF/BNCtW4BEX5TehCqtcIy6bW3Lt1yjHQ/tXJU9YLCLMyhT4ooLjTl+lQPB0olKgjtU5jxM0/rQF0ySVMMR8kuE6v/Piz2hkL6HWlvQ154z2i0PKHhL5YyXul95Xu96BqJeRtlSITAJzBHR9j2mLAa2LMawacal1v147mpD0D4E98toehSlhYmQiF+mKC4i0HdNXSMdcBkPfiu/O74IQYfQ2xaDZkUTLm515gWFroxagcQ3PaRIk6hlWpAe1t/9xE0GZjJXBPr+jvSeHYUtEtvlOyAtC8OVIzQoCJ5dWW54LC8ycG/gSwmROV3bnAyRYCuwaMRg4a4XSXp4jZo5eFvIzqCBXRxewDMNKTv9I/DoOiDF1xRNrZSv82rgGHBCD+UHu4pM6nGoRaY8N9dnnODVOe1mM2t51DteVAHyG/KgU1kU5BNZT8dOhcgCmQI7qkFtJnmooEb4M4jqkn6WAlbocn8kDPb9i9StD0o7vWuOq8CwA108FrGYe3R82gJr587y6c71zuTQP1w1d6ClOU1AptMqji52dMuNMYnd/4yNfIviBKjVtQ9KG87/o/yaFODaBYEK7JiUShEUBBOsJaxrvJJtlT");

// The same synthetic entry the Desktop side of this vector reads back through VaultService.
const ENTRY = Object.freeze({
    id: "b2c3d4e5-f607-1829-384a-5b6c7d8e9f01",
    name: "Atlas Workspace <>&'\"",
    username: "atlas.user@example.test",
    password: "synthetic-P4ss € \\ \"quoted\"",
    url: "https://workspace.example.test/sign-in?a=1&b=2",
    notes: "東京\nlinha dois\ttab",
    category: "Interop",
    tags: ["alpha", "東京", "shared"],
    isFavorite: true
});

function compose(aad, nonce, ciphertextAndTag) {
    const result = new Uint8Array(aad.length + nonce.length + ciphertextAndTag.length);
    result.set(aad);
    result.set(nonce, aad.length);
    result.set(ciphertextAndTag, aad.length + nonce.length);
    return result;
}

let plaintext; let aad; let encrypted; let pvlt; let decrypted;
try {
    plaintext = serializeVaultEntryPayload(ENTRY_ID, ENTRY);
    assert.equal(plaintext.length, 512, "the payload lands on a Desktop padding bucket");
    const json = new TextDecoder().decode(plaintext);
    assert.equal(json.includes("\\u003C"), true, "HTML-sensitive ASCII uses the System.Text.Json escape");
    assert.equal(json.includes("\\u20AC"), true, "non-ASCII uses the System.Text.Json escape");
    assert.equal(json.includes("://workspace"), true, "a forward slash is not escaped, as System.Text.Json leaves it");
    assert.equal(json.indexOf("\"isFavorite\":true") > json.indexOf("\"tags\":"), true, "property order follows the Desktop payload record");

    aad = createVaultEntryAssociatedData(HEADER, ENTRY_ID, plaintext.length);
    assert.deepEqual(aad, EXPECTED_AAD);
    assert.equal(aad[5], 2, "the authenticated purpose is VaultEntry, never VaultNote");

    const key = await crypto.subtle.importKey("raw", VEK, { name: "AES-GCM" }, false, ["encrypt"]);
    encrypted = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: NONCE, additionalData: aad, tagLength: 128 }, key, plaintext));
    pvlt = compose(aad, NONCE, encrypted);
    assert.deepEqual(pvlt, EXPECTED_PVLT, "the browser reproduces the frozen VaultEntry envelope byte for byte");

    decrypted = await decryptVaultEntry(VEK, prepareVaultEntryForDecrypt(HEADER, ENTRY_ID, pvlt).envelope);
    const decoded = decodeVaultEntryPayload(decrypted, ENTRY_ID);
    assert.deepEqual(decoded, Object.freeze({ ...ENTRY, tags: Object.freeze([...ENTRY.tags]) }));
    assert.equal("revision" in decoded, false, "revision is record metadata, never encrypted payload");
    assert.equal("pad" in decoded, false);

    const sparse = Object.freeze({ ...ENTRY, name: "A", username: "", password: "", url: "", notes: "", category: null, tags: [] });
    assert.equal(serializeVaultEntryPayload(ENTRY_ID, sparse).length, 256, "a sparse entry still pads to the smallest Desktop bucket");
    assert.equal(serializeVaultEntryPayload(ENTRY_ID, Object.freeze({ ...sparse, notes: "x".repeat(600) })).length, 1024);
    assert.equal(serializeVaultEntryPayload(ENTRY_ID, Object.freeze({ ...sparse, notes: "x".repeat(5000) })).length, 8192, "beyond the largest bucket the length is a multiple of 4096");
    assert.equal(serializeVaultEntryPayload(ENTRY_ID, Object.freeze({ ...ENTRY, isFavorite: false })).length, 512);

    for (const action of [
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, revision: 1 }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, id: "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee" }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, name: "" }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, name: "" }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, name: "x".repeat(513) }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, username: null }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, password: "x".repeat(4097) }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, url: "x".repeat(4097) }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, notes: "x".repeat(65537) }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, category: "x".repeat(513) }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, isFavorite: "true" }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, tags: [" "] }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, tags: [""] }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, tags: ["x".repeat(257)] }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, tags: Array.from({ length: 129 }, () => "t") }),
        () => serializeVaultEntryPayload(ENTRY_ID, { ...ENTRY, tags: null }),
        () => serializeVaultEntryPayload(new Uint8Array(16), ENTRY)
    ]) {
        assert.throws(action);
    }
} finally {
    for (const bytes of [plaintext, aad, encrypted, pvlt, decrypted, VEK, NONCE, ENTRY_ID, HEADER.vaultId, HEADER.vaultKeyId, EXPECTED_AAD, EXPECTED_PVLT]) {
        bytes?.fill?.(0);
    }
}

const source = await readFile(new URL("../../src/PocketVault.BrowserCore/src/records/vault-entry-encryption.js", import.meta.url), "utf8");
for (const forbidden of ["Math.random", "fetch(", "localStorage", "sessionStorage", "indexedDB", "console."]) {
    assert.equal(source.includes(forbidden), false, `the entry encoder must not contain ${forbidden}`);
}

console.log("Browser-to-Desktop VaultEntry encryption interoperability vector passed.");
