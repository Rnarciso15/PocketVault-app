// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import setupWasm from "./node_modules/argon2id/lib/setup.js";

const output = document.getElementById("output");

const write = (value = "") => {
    output.textContent += value + "\n";
};

const hexToBytes = (hex) =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(value => parseInt(value, 16))
    );

const toHex = (bytes) =>
    Array.from(bytes)
        .map(value => value.toString(16).padStart(2, "0"))
        .join("")
        .toUpperCase();

const EXPECTED_MASTER_KEY =
    "9A9144CB8221C06D7D1527B3DBC876E62B16C6AF7C5B3C5C8876076D50FA290A";

const EXPECTED_VEK =
    "202122232425262728292A2B2C2D2E2F" +
    "303132333435363738393A3B3C3D3E3F";

const EXPECTED_PASSWORD =
    "50C3A1737377C3B672642DE282AC2D73796E746865746963";

const HEADER_AAD =
    "50564843020000000100112233445566778899AABBCCDDEEFF" +
    "01000400000000000300000004000102030405060708090A0B0C0D0E0F01";

const ENVELOPE_HEADER =
    "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
    "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
    "00112233445566778899AABBCCDDEEFF";

const NONCE =
    "404142434445464748494A4B";

const CIPHERTEXT =
    "2FE745EB383388FB1C4F5557459357C699AB29F575EE6B1176389C0038457C2B";

const TAG =
    "F744CD077DECC7A248453DBAC0057FF0";

const ENTRY_ENVELOPE =
    "50564C5402020100102132435465768798A9BACBDCEDFE0F00000001112233445566778899AABBCCDDEEFF000C100000020000112233445566778899AABBCCDDEEFF505152535455565758595A5BCA82C1761315553C053D38295E3DB782E9D9790955C14E389AD1E163D16B0D5B83A525BC0244DC1443A25C64C3E1C1BB963518745178B85D2CD86C526EA61B21CF0F6D84A5705DD9B5CA4DEC9EDA1CEB9A6991906D6C5DCCA6211A617051A3186D8C071822E4C8CBE4D8B4807C2A7D95A215900CB26F58BB14D980DE1C6B0B0F5248484F3578EB2C1CAA95B56836EBCA24FA1A6DCFE0BD4770ECCE2C3E5B79673506B02CB1CDD98540F94F98E0A65E8BEBA6AC6B739D8DDBE98219793FAF76EAE13FE0BEA37E007359E6B77472FC3DCCAE7B2C52C3553EFFBF582ED56DA9F7CB96AB64A665DAE2A9228112E5A821295626399B3CB5B24E58F1B8ED66ABB582862467D6925026AE18E2550A88935DAC280E32F8C6510C0506BF972D434EE01EE2EEE21DFB4691CC49A9BB953EC0ACA64CCCB060E2D9175705D55B5E74EBAF7AD232C2C12C333440B68472E12C57AAF2D397AE2EF2DE295BBA62926D03C6C73BE9097B87E8D12C7A9A622597D3BBD22A5E5DF8C099A53D63B664DEE36E879BE09481DB5E8A329E0DB00B33DDD9093C774F31AA79041AA6B44C2BCBA47E58E2A98CDD3502EFCD79C37ED60513E5B92909E1A87862B570CDA62AB7691B3535264E884D8446F632440E04DDE74D7654675E280969FF0D05C609AC3BCDADA30992AE9B29EAD3B4557534633034662904A66EEFD96E164D01B8BC3F3A5CF1D1F03E4338157FDDCB80A001E2A50714401F3962DC";

const EXPECTED_ENTRY_ID =
    "11223344-5566-7788-99aa-bbccddeeff00";

const EXPECTED_VAULT_ID_HEX =
    "00112233445566778899AABBCCDDEEFF";

const EXPECTED_KEY_ID_HEX =
    "102132435465768798A9BACBDCEDFE0F";

const password =
    new TextEncoder().encode("Pásswörd-€-synthetic");

const salt =
    hexToBytes("000102030405060708090A0B0C0D0E0F");

output.textContent = "";

write("PocketVault Browser Crypto Proof");
write("================================");
write("");

write("1. UTF-8");
write("--------");
write(`Actual:   ${toHex(password)}`);
write(`Expected: ${EXPECTED_PASSWORD}`);

if (toHex(password) !== EXPECTED_PASSWORD) {
    throw new Error("UTF-8 mismatch");
}

write("PASS");
write("");

const loadWasm = async (path, importObject) => {
    const response = await fetch(path);

    if (!response.ok) {
        throw new Error(
            `Failed to load ${path}: HTTP ${response.status}`
        );
    }

    return WebAssembly.instantiate(
        await response.arrayBuffer(),
        importObject
    );
};

let masterKey = null;
let decrypted = null;
let entryPlaintext = null;
let entryEnvelopeBytes = null;

try {
    write("2. Argon2id");
    write("-----------");
    write("Memory:      262144 KiB");
    write("Iterations:  3");
    write("Parallelism: 4");

    const started = performance.now();

    const argon2id = await setupWasm(
        importObject =>
            loadWasm(
                "./node_modules/argon2id/dist/simd.wasm",
                importObject
            ),
        importObject =>
            loadWasm(
                "./node_modules/argon2id/dist/no-simd.wasm",
                importObject
            )
    );

    masterKey = argon2id({
        password,
        salt,
        parallelism: 4,
        passes: 3,
        memorySize: 262144,
        tagLength: 32
    });

    const elapsed = performance.now() - started;

    write(`Actual:   ${toHex(masterKey)}`);
    write(`Expected: ${EXPECTED_MASTER_KEY}`);
    write(`Time:     ${elapsed.toFixed(0)} ms`);

    if (toHex(masterKey) !== EXPECTED_MASTER_KEY) {
        throw new Error("Argon2id mismatch");
    }

    write("PASS");
    write("");

    write("3. AES-256-GCM Desktop envelope");
    write("-------------------------------");

    const cryptoKey = await crypto.subtle.importKey(
        "raw",
        masterKey,
        { name: "AES-GCM" },
        false,
        ["decrypt"]
    );

    const aad = new Uint8Array([
        ...hexToBytes(ENVELOPE_HEADER),
        ...hexToBytes(HEADER_AAD)
    ]);

    const encrypted = new Uint8Array([
        ...hexToBytes(CIPHERTEXT),
        ...hexToBytes(TAG)
    ]);

    const plaintext = await crypto.subtle.decrypt(
        {
            name: "AES-GCM",
            iv: hexToBytes(NONCE),
            additionalData: aad,
            tagLength: 128
        },
        cryptoKey,
        encrypted
    );

    decrypted = new Uint8Array(plaintext);

    write(`Actual VEK:   ${toHex(decrypted)}`);
    write(`Expected VEK: ${EXPECTED_VEK}`);

    if (toHex(decrypted) !== EXPECTED_VEK) {
        throw new Error("VEK mismatch");
    }

    write("PASS");
    write("");

    write("4. VaultEntry Desktop -> Browser");
    write("--------------------------------");

    entryEnvelopeBytes = hexToBytes(ENTRY_ENVELOPE);

    if (entryEnvelopeBytes.length !== 606) {
        throw new Error("VaultEntry envelope length mismatch");
    }

    const entryHeader = entryEnvelopeBytes.slice(0, 66);

    if (toHex(entryHeader.slice(0, 4)) !== "50564C54") {
        throw new Error("VaultEntry magic mismatch");
    }

    if (entryHeader[4] !== 2) {
        throw new Error("VaultEntry version mismatch");
    }

    if (entryHeader[5] !== 2) {
        throw new Error("VaultEntry purpose mismatch");
    }

    if (entryHeader[6] !== 1) {
        throw new Error("VaultEntry algorithm mismatch");
    }

    if (entryHeader[7] !== 0) {
        throw new Error("VaultEntry flags mismatch");
    }

    if (toHex(entryHeader.slice(8, 24)) !== EXPECTED_KEY_ID_HEX) {
        throw new Error("VaultEntry KeyId mismatch");
    }

    const view = new DataView(
        entryHeader.buffer,
        entryHeader.byteOffset,
        entryHeader.byteLength
    );

    if (view.getUint32(24, false) !== 1) {
        throw new Error("VaultEntry binding mismatch");
    }

    if (
        toHex(entryHeader.slice(28, 44)) !==
        "112233445566778899AABBCCDDEEFF00"
    ) {
        throw new Error("VaultEntry RecordId mismatch");
    }

    if (entryHeader[44] !== 12) {
        throw new Error("VaultEntry nonce length mismatch");
    }

    if (entryHeader[45] !== 16) {
        throw new Error("VaultEntry tag length mismatch");
    }

    const ciphertextLength = view.getUint32(46, false);

    if (ciphertextLength !== 512) {
        throw new Error("VaultEntry ciphertext length mismatch");
    }

    if (toHex(entryHeader.slice(50, 66)) !== EXPECTED_VAULT_ID_HEX) {
        throw new Error("VaultEntry VaultId mismatch");
    }

    const nonceStart = 66;
    const ciphertextStart = nonceStart + 12;
    const tagStart = ciphertextStart + ciphertextLength;

    if (tagStart + 16 !== entryEnvelopeBytes.length) {
        throw new Error("VaultEntry envelope structure mismatch");
    }

    const entryNonce =
        entryEnvelopeBytes.slice(nonceStart, ciphertextStart);

    const entryCiphertext =
        entryEnvelopeBytes.slice(ciphertextStart, tagStart);

    const entryTag =
        entryEnvelopeBytes.slice(tagStart, tagStart + 16);

    const vekKey = await crypto.subtle.importKey(
        "raw",
        decrypted,
        { name: "AES-GCM" },
        false,
        ["decrypt"]
    );

    const entryEncrypted = new Uint8Array(
        entryCiphertext.length + entryTag.length
    );

    entryEncrypted.set(entryCiphertext, 0);
    entryEncrypted.set(entryTag, entryCiphertext.length);

    const decryptedEntryBuffer = await crypto.subtle.decrypt(
        {
            name: "AES-GCM",
            iv: entryNonce,
            additionalData: entryHeader,
            tagLength: 128
        },
        vekKey,
        entryEncrypted
    );

    entryPlaintext = new Uint8Array(decryptedEntryBuffer);

    if (entryPlaintext.length !== 512) {
        throw new Error("VaultEntry plaintext length mismatch");
    }

    const entryJson =
        JSON.parse(new TextDecoder().decode(entryPlaintext));

    if (entryJson.id !== EXPECTED_ENTRY_ID) {
        throw new Error("VaultEntry id mismatch");
    }

    if (entryJson.name !== "Browser interoperability") {
        throw new Error("VaultEntry name mismatch");
    }

    if (entryJson.username !== "synthetic@example.test") {
        throw new Error("VaultEntry username mismatch");
    }

    if (entryJson.password !== "Synthetic-Password-123!") {
        throw new Error("VaultEntry password mismatch");
    }

    if (entryJson.url !== "https://example.test") {
        throw new Error("VaultEntry URL mismatch");
    }

    if (
        entryJson.notes !==
        "PocketVault browser interoperability fixture"
    ) {
        throw new Error("VaultEntry notes mismatch");
    }

    if (entryJson.category !== "Interop") {
        throw new Error("VaultEntry category mismatch");
    }

    if (
        !Array.isArray(entryJson.tags) ||
        entryJson.tags.length !== 2 ||
        entryJson.tags[0] !== "browser" ||
        entryJson.tags[1] !== "synthetic"
    ) {
        throw new Error("VaultEntry tags mismatch");
    }

    if (entryJson.isFavorite !== true) {
        throw new Error("VaultEntry favorite mismatch");
    }

    if (
        typeof entryJson.pad !== "string" ||
        entryJson.pad.length === 0
    ) {
        throw new Error("VaultEntry padding mismatch");
    }

    write(`Envelope:  ${entryEnvelopeBytes.length} bytes`);
    write(`Plaintext: ${entryPlaintext.length} bytes`);
    write(`Entry:     ${entryJson.name}`);
    write(`Username:  ${entryJson.username}`);
    write("PASS");
    write("");

    write("================================");
    write("PASS: Desktop -> Browser crypto interoperability confirmed.");
} catch (error) {
    write("");
    write(`FAIL: ${error.message}`);
    console.error(error);
} finally {
    password.fill(0);
    salt.fill(0);

    if (masterKey instanceof Uint8Array) {
        masterKey.fill(0);
    }

    if (decrypted instanceof Uint8Array) {
        decrypted.fill(0);
    }

    if (entryPlaintext instanceof Uint8Array) {
        entryPlaintext.fill(0);
    }

    if (entryEnvelopeBytes instanceof Uint8Array) {
        entryEnvelopeBytes.fill(0);
    }
}
