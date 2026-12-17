// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const hex = value => Uint8Array.from(value.match(/.{2}/g), byte => Number.parseInt(byte, 16));

export function createSyntheticUnlockFixture() {
    return {
        password: "Pásswörd-€-synthetic",
        expectedVek: "202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F",
        header: {
            formatVersion: 2,
            schemaVersion: 1,
            vaultId: "00112233445566778899AABBCCDDEEFF",
            kdfAlgorithm: 1,
            kdfParameters: { memoryKiB: 262144, iterations: 3, parallelism: 4 },
            salt: "000102030405060708090A0B0C0D0E0F",
            vaultKeyId: "102132435465768798A9BACBDCEDFE0F",
            wrappedVaultKey:
                "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
                "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
                "00112233445566778899AABBCCDDEEFF" +
                "404142434445464748494A4B" +
                "2FE745EB383388FB1C4F5557459357C699AB29F575EE6B1176389C0038457C2B" +
                "F744CD077DECC7A248453DBAC0057FF0"
        }
    };
}

export function decodeHex(value) {
    return hex(value);
}

export function decodeHeader(fixtureHeader) {
    return {
        formatVersion: fixtureHeader.formatVersion,
        schemaVersion: fixtureHeader.schemaVersion,
        vaultId: hex(fixtureHeader.vaultId),
        kdfAlgorithm: fixtureHeader.kdfAlgorithm,
        kdfParameters: { ...fixtureHeader.kdfParameters },
        salt: hex(fixtureHeader.salt),
        vaultKeyId: hex(fixtureHeader.vaultKeyId),
        wrappedVaultKey: hex(fixtureHeader.wrappedVaultKey)
    };
}

export function scrubHeader(header) {
    header.vaultId.fill(0);
    header.salt.fill(0);
    header.vaultKeyId.fill(0);
    header.wrappedVaultKey.fill(0);
}
