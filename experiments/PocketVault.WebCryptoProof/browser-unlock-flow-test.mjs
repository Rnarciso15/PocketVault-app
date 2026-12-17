// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import fs from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { webcrypto } from "node:crypto";

if (!globalThis.crypto) {
    globalThis.crypto = webcrypto;
}

const __dirname =
    path.dirname(fileURLToPath(import.meta.url));

const securityRoot =
    path.resolve(
        __dirname,
        "../../src/PocketVault.Web/wwwroot/security"
    );

const originalFetch = globalThis.fetch;

globalThis.fetch = async resource => {
    const url =
        typeof resource === "string"
            ? resource
            : resource.url;

    const prefix = "/security/";

    if (!url.startsWith(prefix)) {
        throw new Error(
            `Unexpected fetch during browser unlock proof: ${url}`
        );
    }

    const relativePath =
        url.slice(prefix.length);

    const bytes =
        await fs.readFile(
            path.join(
                securityRoot,
                relativePath
            )
        );

    return new Response(bytes, {
        status: 200
    });
};

const {
    prepareVaultHeaderForUnlock
} = await import(
    "../../src/PocketVault.BrowserCore/src/headers/vault-header.js"
);

const {
    deriveMasterKey
} = await import(
    "../../src/PocketVault.Web/Client/security/argon2id-loader.js"
);

const {
    unwrapVaultKey
} = await import(
    "../../src/PocketVault.BrowserCore/src/keys/wrapped-vault-key.js"
);

const {
    prepareVaultEntryForDecrypt
} = await import(
    "../../src/PocketVault.BrowserCore/src/records/vault-entry-context.js"
);

const {
    decryptVaultEntry
} = await import(
    "../../src/PocketVault.BrowserCore/src/records/vault-entry.js"
);

const {
    decodeVaultEntryPayload
} = await import(
    "../../src/PocketVault.BrowserCore/src/records/vault-entry-payload.js"
);

const WRAPPED_VAULT_KEY =
    "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
    "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
    "00112233445566778899AABBCCDDEEFF" +
    "404142434445464748494A4B" +
    "2FE745EB383388FB1C4F5557459357C699AB29F575EE6B1176389C0038457C2B" +
    "F744CD077DECC7A248453DBAC0057FF0";

const ENTRY_ENVELOPE =
    "50564C5402020100102132435465768798A9BACBDCEDFE0F" +
    "00000001112233445566778899AABBCCDDEEFF000C1000000200" +
    "00112233445566778899AABBCCDDEEFF" +
    "505152535455565758595A5B" +
    "CA82C1761315553C053D38295E3DB782E9D9790955C14E389AD1E163D16B0D5B" +
    "83A525BC0244DC1443A25C64C3E1C1BB963518745178B85D2CD86C526EA61B21" +
    "CF0F6D84A5705DD9B5CA4DEC9EDA1CEB9A6991906D6C5DCCA6211A617051A318" +
    "6D8C071822E4C8CBE4D8B4807C2A7D95A215900CB26F58BB14D980DE1C6B0B0" +
    "F5248484F3578EB2C1CAA95B56836EBCA24FA1A6DCFE0BD4770ECCE2C3E5B796" +
    "73506B02CB1CDD98540F94F98E0A65E8BEBA6AC6B739D8DDBE98219793FAF76E" +
    "AE13FE0BEA37E007359E6B77472FC3DCCAE7B2C52C3553EFFBF582ED56DA9F7C" +
    "B96AB64A665DAE2A9228112E5A821295626399B3CB5B24E58F1B8ED66ABB58286" +
    "2467D6925026AE18E2550A88935DAC280E32F8C6510C0506BF972D434EE01EE2E" +
    "EE21DFB4691CC49A9BB953EC0ACA64CCCB060E2D9175705D55B5E74EBAF7AD232" +
    "C2C12C333440B68472E12C57AAF2D397AE2EF2DE295BBA62926D03C6C73BE909" +
    "7B87E8D12C7A9A622597D3BBD22A5E5DF8C099A53D63B664DEE36E879BE09481" +
    "DB5E8A329E0DB00B33DDD9093C774F31AA79041AA6B44C2BCBA47E58E2A98CDD" +
    "3502EFCD79C37ED60513E5B92909E1A87862B570CDA62AB7691B3535264E884D8" +
    "446F632440E04DDE74D7654675E280969FF0D05C609AC3BCDADA30992AE9B29EA" +
    "D3B4557534633034662904A66EEFD96E164D01B8BC3F3A5CF1D1F03E4338" +
    "157FDDCB80A001E2A50714401F3962DC";

const EXPECTED_PAYLOAD =
    "7B226964223A2231313232333334342D353536362D373738382D393961612D626263636464656566663030222C226E616D65223A224272" +
    "6F7773657220696E7465726F7065726162696C697479222C22757365726E616D65223A2273796E746865746963406578616D706C652E7465" +
    "7374222C2270617373776F7264223A2253796E7468657469632D50617373776F72642D31323321222C2275726C223A2268747470733A2F2F" +
    "6578616D706C652E74657374222C226E6F746573223A22506F636B65745661756C742062726F7773657220696E7465726F7065726162696C" +
    "6974792066697874757265222C2263617465676F7279223A22496E7465726F70222C2274616773223A5B2262726F77736572222C2273796E" +
    "746865746963225D2C2269734661766F72697465223A747275652C22706164223A2220202020202020202020202020202020202020202020" +
    "2020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020" +
    "2020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020" +
    "2020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020" +
    "20202020202020227D";

const EXPECTED_VEK =
    "202122232425262728292A2B2C2D2E2F" +
    "303132333435363738393A3B3C3D3E3F";

const hexToBytes = hex =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(
            value => parseInt(value, 16)
        )
    );

const bytesToHex = bytes =>
    Array.from(bytes)
        .map(
            value =>
                value
                    .toString(16)
                    .padStart(2, "0")
        )
        .join("")
        .toUpperCase();

const password =
    new TextEncoder().encode(
        "Pásswörd-€-synthetic"
    );

const header = {
    formatVersion: 2,
    schemaVersion: 1,
    vaultId: hexToBytes(
        "00112233445566778899AABBCCDDEEFF"
    ),
    kdfAlgorithm: 1,
    kdfParameters: {
        memoryKiB: 256 * 1024,
        iterations: 3,
        parallelism: 4
    },
    salt: hexToBytes(
        "000102030405060708090A0B0C0D0E0F"
    ),
    vaultKeyId: hexToBytes(
        "102132435465768798A9BACBDCEDFE0F"
    ),
    wrappedVaultKey:
        hexToBytes(WRAPPED_VAULT_KEY)
};

const entryId = hexToBytes(
    "112233445566778899AABBCCDDEEFF00"
);

const serializedEntry =
    hexToBytes(ENTRY_ENVELOPE);

const expectedPayload =
    hexToBytes(EXPECTED_PAYLOAD);

let masterKey = null;
let vaultKey = null;
let plaintext = null;

try {
    const preparedHeader =
        prepareVaultHeaderForUnlock(header);

    masterKey = await deriveMasterKey(
        password,
        header.salt,
        header.kdfParameters
    );

    vaultKey = await unwrapVaultKey(
        masterKey,
        preparedHeader.additionalAuthenticatedData,
        preparedHeader.wrappedVaultKeyEnvelope
    );

    assert.equal(
        bytesToHex(vaultKey),
        EXPECTED_VEK,
        "browser unlock flow must recover the exact Desktop VEK"
    );

    const preparedEntry =
        prepareVaultEntryForDecrypt(
            header,
            entryId,
            serializedEntry
        );

    plaintext = await decryptVaultEntry(
        vaultKey,
        preparedEntry.envelope
    );

    assert.equal(
        plaintext.length,
        512,
        "Desktop VaultEntry plaintext must be exactly 512 bytes"
    );

    assert.deepEqual(
        plaintext,
        expectedPayload,
        "browser must recover the exact Desktop VaultEntry payload"
    );

    const entry = decodeVaultEntryPayload(
        plaintext,
        entryId
    );

    assert.equal(
        entry.id,
        "11223344-5566-7788-99aa-bbccddeeff00"
    );

    assert.equal(
        entry.name,
        "Browser interoperability"
    );

    assert.equal(
        entry.username,
        "synthetic@example.test"
    );

    assert.equal(
        entry.password,
        "Synthetic-Password-123!"
    );

    assert.equal(
        entry.url,
        "https://example.test"
    );

    assert.equal(
        entry.notes,
        "PocketVault browser interoperability fixture"
    );

    assert.equal(
        entry.category,
        "Interop"
    );

    assert.deepEqual(
        entry.tags,
        ["browser", "synthetic"]
    );

    assert.equal(
        entry.isFavorite,
        true
    );

    console.log(
        "PASS: Password -> Argon2id -> MK -> wrapped VEK -> VaultEntry -> validated payload."
    );

    console.log(
        "PASS: browser recovered the exact 512-byte Desktop payload."
    );

    console.log(
        "PASS: production browser crypto chain matches Desktop end-to-end."
    );
} finally {
    password.fill(0);

    header.salt.fill(0);
    header.vaultId.fill(0);
    header.vaultKeyId.fill(0);
    header.wrappedVaultKey.fill(0);

    entryId.fill(0);
    serializedEntry.fill(0);
    expectedPayload.fill(0);

    if (masterKey instanceof Uint8Array) {
        masterKey.fill(0);
    }

    if (vaultKey instanceof Uint8Array) {
        vaultKey.fill(0);
    }

    if (plaintext instanceof Uint8Array) {
        plaintext.fill(0);
    }

    globalThis.fetch = originalFetch;
}
