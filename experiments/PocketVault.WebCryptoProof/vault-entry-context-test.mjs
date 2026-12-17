// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";

import {
    prepareVaultEntryForDecrypt
} from "../../src/PocketVault.BrowserCore/src/records/vault-entry-context.js";

const hexToBytes = hex =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(
            value => parseInt(value, 16)
        )
    );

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

const header = {
    vaultId: hexToBytes(
        "00112233445566778899AABBCCDDEEFF"
    ),
    vaultKeyId: hexToBytes(
        "102132435465768798A9BACBDCEDFE0F"
    )
};

const entryId = hexToBytes(
    "112233445566778899AABBCCDDEEFF00"
);

const serializedEnvelope =
    hexToBytes(ENTRY_ENVELOPE);

function expectReject(name, action) {
    try {
        action();
    } catch {
        console.log(`PASS reject: ${name}`);
        return;
    }

    throw new Error(
        `Expected rejection: ${name}`
    );
}

try {
    const prepared =
        prepareVaultEntryForDecrypt(
            header,
            entryId,
            serializedEnvelope
        );

    assert.equal(
        prepared.envelope.ciphertext.length,
        512
    );

    console.log(
        "PASS: VaultEntry identity context matches Desktop."
    );

    const wrongVaultKeyId =
        header.vaultKeyId.slice();

    try {
        wrongVaultKeyId[0] ^= 0x01;

        expectReject(
            "wrong VaultKeyId",
            () =>
                prepareVaultEntryForDecrypt(
                    {
                        ...header,
                        vaultKeyId:
                            wrongVaultKeyId
                    },
                    entryId,
                    serializedEnvelope
                )
        );
    } finally {
        wrongVaultKeyId.fill(0);
    }

    const wrongVaultId =
        header.vaultId.slice();

    try {
        wrongVaultId[0] ^= 0x01;

        expectReject(
            "wrong VaultId",
            () =>
                prepareVaultEntryForDecrypt(
                    {
                        ...header,
                        vaultId: wrongVaultId
                    },
                    entryId,
                    serializedEnvelope
                )
        );
    } finally {
        wrongVaultId.fill(0);
    }

    const wrongEntryId =
        entryId.slice();

    try {
        wrongEntryId[0] ^= 0x01;

        expectReject(
            "wrong EntryId",
            () =>
                prepareVaultEntryForDecrypt(
                    header,
                    wrongEntryId,
                    serializedEnvelope
                )
        );
    } finally {
        wrongEntryId.fill(0);
    }

    expectReject(
        "empty EntryId",
        () =>
            prepareVaultEntryForDecrypt(
                header,
                new Uint8Array(16),
                serializedEnvelope
            )
    );

    expectReject(
        "wrong EntryId length",
        () =>
            prepareVaultEntryForDecrypt(
                header,
                new Uint8Array(15),
                serializedEnvelope
            )
    );

    console.log(
        "PASS: VaultEntry identity context is fail-closed."
    );
} finally {
    header.vaultId.fill(0);
    header.vaultKeyId.fill(0);
    entryId.fill(0);
    serializedEnvelope.fill(0);
}
