// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const MAGIC = new Uint8Array([0x50, 0x56, 0x4c, 0x54]); // PVLT

const HEADER_SIZE = 66;
const NONCE_SIZE = 12;
const TAG_SIZE = 16;
const MAX_CIPHERTEXT_SIZE = 1024 * 1024;

const CURRENT_VERSION = 2;
const AES_256_GCM = 1;

export const EnvelopePurpose = Object.freeze({
    WrappedVaultKey: 1,
    VaultEntry: 2,
    BackupMetadata: 3,
    FidoWrappedVaultKey: 4,
    DeviceWrappedVaultKey: 5,
    RecoveryWrappedVaultKey: 6,
    TotpSecret: 7,
    PrivateMetadata: 8,
    VaultNote: 9,
    VaultDocumentHeader: 10,
    VaultDocumentChunk: 11,
    VaultDocumentMetadata: 12
});

function fail(message) {
    throw new Error(`Invalid PocketVault envelope: ${message}`);
}

function requireUint8Array(value) {
    if (!(value instanceof Uint8Array)) {
        throw new TypeError("PocketVault envelope must be a Uint8Array.");
    }
}

function readUint32BE(bytes, offset) {
    return new DataView(
        bytes.buffer,
        bytes.byteOffset + offset,
        4
    ).getUint32(0, false);
}

function bytesEqualAt(bytes, expected, offset) {
    for (let i = 0; i < expected.length; i++) {
        if (bytes[offset + i] !== expected[i]) {
            return false;
        }
    }

    return true;
}

function copyRange(bytes, start, length) {
    return bytes.slice(start, start + length);
}

export function parseEnvelope(bytes, expected) {
    requireUint8Array(bytes);

    if (
        expected === null ||
        typeof expected !== "object" ||
        !Number.isInteger(expected.purpose) ||
        !Number.isInteger(expected.bindingVersion)
    ) {
        throw new TypeError(
            "PocketVault envelope requires an expected purpose and binding version."
        );
    }

    if (bytes.length < HEADER_SIZE) {
        fail("header is truncated");
    }

    if (!bytesEqualAt(bytes, MAGIC, 0)) {
        fail("magic is not PVLT");
    }

    const version = bytes[4];
    const purpose = bytes[5];
    const algorithm = bytes[6];
    const flags = bytes[7];

    if (version !== CURRENT_VERSION) {
        fail(`unsupported version ${version}`);
    }

    if (algorithm !== AES_256_GCM) {
        fail(`unsupported algorithm ${algorithm}`);
    }

    if (flags !== 0) {
        fail("unsupported flags");
    }

    const bindingVersion = readUint32BE(bytes, 24);
    const nonceLength = bytes[44];
    const tagLength = bytes[45];
    const ciphertextLength = readUint32BE(bytes, 46);

    if (nonceLength !== NONCE_SIZE) {
        fail(`nonce length must be ${NONCE_SIZE}`);
    }

    if (tagLength !== TAG_SIZE) {
        fail(`tag length must be ${TAG_SIZE}`);
    }

    if (ciphertextLength > MAX_CIPHERTEXT_SIZE) {
        fail("ciphertext exceeds maximum size");
    }

    const expectedLength =
        HEADER_SIZE +
        nonceLength +
        ciphertextLength +
        tagLength;

    if (bytes.length !== expectedLength) {
        fail("serialized length does not match header");
    }

    if (purpose !== expected.purpose) {
        fail(`unexpected purpose ${purpose}`);
    }

    if (bindingVersion !== expected.bindingVersion) {
        fail(`unexpected binding version ${bindingVersion}`);
    }

    const nonceOffset = HEADER_SIZE;
    const ciphertextOffset = nonceOffset + nonceLength;
    const tagOffset = ciphertextOffset + ciphertextLength;

    return Object.freeze({
        version,
        purpose,
        algorithm,
        bindingVersion,

        keyId: copyRange(bytes, 8, 16),
        recordId: copyRange(bytes, 28, 16),
        vaultId: copyRange(bytes, 50, 16),

        aad: copyRange(bytes, 0, HEADER_SIZE),
        nonce: copyRange(bytes, nonceOffset, nonceLength),
        ciphertext: copyRange(
            bytes,
            ciphertextOffset,
            ciphertextLength
        ),
        tag: copyRange(bytes, tagOffset, tagLength)
    });
}