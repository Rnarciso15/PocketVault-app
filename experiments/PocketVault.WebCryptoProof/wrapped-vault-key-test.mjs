// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { webcrypto } from "node:crypto";

import {
    EnvelopePurpose,
    parseEnvelope
} from "../../src/PocketVault.BrowserCore/src/envelopes/envelope.js";

import {
    unwrapVaultKey
} from "../../src/PocketVault.BrowserCore/src/keys/wrapped-vault-key.js";

if (!globalThis.crypto) {
    globalThis.crypto = webcrypto;
}

const hexToBytes = hex =>
    Uint8Array.from(
        hex.match(/.{2}/g).map(value => parseInt(value, 16))
    );

const bytesToHex = bytes =>
    Array.from(bytes)
        .map(value => value.toString(16).padStart(2, "0"))
        .join("")
        .toUpperCase();

const MASTER_KEY =
    "9A9144CB8221C06D7D1527B3DBC876E62B16C6AF7C5B3C5C8876076D50FA290A";

const EXPECTED_VEK =
    "202122232425262728292A2B2C2D2E2F" +
    "303132333435363738393A3B3C3D3E3F";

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

function createEnvelopeBytes() {
    return hexToBytes(
        ENVELOPE_HEADER +
        NONCE +
        CIPHERTEXT +
        TAG
    );
}

function parseWrappedEnvelope(bytes = createEnvelopeBytes()) {
    return parseEnvelope(
        bytes,
        {
            purpose: EnvelopePurpose.WrappedVaultKey,
            bindingVersion: 1
        }
    );
}

async function expectReject(name, action) {
    try {
        await action();
    } catch {
        console.log(`PASS reject: ${name}`);
        return;
    }

    throw new Error(
        `Expected rejection: ${name}`
    );
}

let masterKey = hexToBytes(MASTER_KEY);
let headerAad = hexToBytes(HEADER_AAD);
let vek = null;

try {
    const envelope = parseWrappedEnvelope();

    vek = await unwrapVaultKey(
        masterKey,
        headerAad,
        envelope
    );

    if (bytesToHex(vek) !== EXPECTED_VEK) {
        throw new Error(
            "Desktop wrapped VEK vector mismatch."
        );
    }

    console.log(
        "PASS: Desktop wrapped VEK decrypts in production browser module."
    );

    await expectReject(
        "wrong master key",
        async () => {
            const wrongMasterKey = masterKey.slice();

            try {
                wrongMasterKey[0] ^= 0x01;

                await unwrapVaultKey(
                    wrongMasterKey,
                    headerAad,
                    envelope
                );
            } finally {
                wrongMasterKey.fill(0);
            }
        }
    );

    await expectReject(
        "tampered PVHC",
        async () => {
            const tamperedAad = headerAad.slice();

            try {
                tamperedAad[0] ^= 0x01;

                await unwrapVaultKey(
                    masterKey,
                    tamperedAad,
                    envelope
                );
            } finally {
                tamperedAad.fill(0);
            }
        }
    );

    await expectReject(
        "tampered ciphertext",
        async () => {
            const tamperedCiphertext =
                envelope.ciphertext.slice();

            try {
                tamperedCiphertext[0] ^= 0x01;

                await unwrapVaultKey(
                    masterKey,
                    headerAad,
                    {
                        ...envelope,
                        ciphertext: tamperedCiphertext
                    }
                );
            } finally {
                tamperedCiphertext.fill(0);
            }
        }
    );

    await expectReject(
        "tampered tag",
        async () => {
            const tamperedTag = envelope.tag.slice();

            try {
                tamperedTag[0] ^= 0x01;

                await unwrapVaultKey(
                    masterKey,
                    headerAad,
                    {
                        ...envelope,
                        tag: tamperedTag
                    }
                );
            } finally {
                tamperedTag.fill(0);
            }
        }
    );

    await expectReject(
        "wrong master key length",
        () =>
            unwrapVaultKey(
                new Uint8Array(31),
                headerAad,
                envelope
            )
    );

    await expectReject(
        "wrong wrapped VEK ciphertext length",
        () =>
            unwrapVaultKey(
                masterKey,
                headerAad,
                {
                    ...envelope,
                    ciphertext: new Uint8Array(31)
                }
            )
    );

    console.log(
        "PASS: production wrapped vault key unwrap is fail-closed."
    );
} finally {
    masterKey.fill(0);
    headerAad.fill(0);

    if (vek instanceof Uint8Array) {
        vek.fill(0);
    }
}
