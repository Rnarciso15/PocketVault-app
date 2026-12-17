// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const MAGIC = new Uint8Array([0x50, 0x56, 0x48, 0x43]); // PVHC

const CONTEXT_SIZE = 55;
const CURRENT_FORMAT_VERSION = 2;

const MINIMUM_SCHEMA_VERSION = 1;
const SUPPORTED_SCHEMA_VERSION = 2;

const ARGON2ID = 1;

const MINIMUM_MEMORY_KIB = 64 * 1024;
const MAXIMUM_MEMORY_KIB = 1024 * 1024;

const MINIMUM_ITERATIONS = 1;
const MAXIMUM_ITERATIONS = 10;

const MINIMUM_PARALLELISM = 1;
const MAXIMUM_PARALLELISM = 16;

const SALT_SIZE = 16;
const WRAPPED_VAULT_KEY_PURPOSE = 1;

function fail(message) {
    throw new Error(`Invalid PocketVault vault header context: ${message}`);
}

function requireUint8Array(value) {
    if (!(value instanceof Uint8Array)) {
        throw new TypeError(
            "PocketVault vault header context must be a Uint8Array."
        );
    }
}

function bytesEqualAt(bytes, expected, offset) {
    for (let i = 0; i < expected.length; i++) {
        if (bytes[offset + i] !== expected[i]) {
            return false;
        }
    }

    return true;
}

function readUint32BE(bytes, offset) {
    return new DataView(
        bytes.buffer,
        bytes.byteOffset + offset,
        4
    ).getUint32(0, false);
}

function readInt32BE(bytes, offset) {
    return new DataView(
        bytes.buffer,
        bytes.byteOffset + offset,
        4
    ).getInt32(0, false);
}

function validateContextFields(header) {
    if (header === null || typeof header !== "object") {
        throw new TypeError(
            "PocketVault vault header is required."
        );
    }

    requireUint8Array(header.vaultId);
    requireUint8Array(header.salt);

    if (header.formatVersion !== CURRENT_FORMAT_VERSION) {
        fail(`unsupported format version ${header.formatVersion}`);
    }

    if (
        !Number.isInteger(header.schemaVersion) ||
        header.schemaVersion < MINIMUM_SCHEMA_VERSION ||
        header.schemaVersion > SUPPORTED_SCHEMA_VERSION
    ) {
        fail(`unsupported schema version ${header.schemaVersion}`);
    }

    if (header.vaultId.length !== 16) {
        fail("vault identifier must be exactly 16 bytes");
    }

    if (header.vaultId.every(value => value === 0)) {
        fail("vault identifier is empty");
    }

    if (header.kdfAlgorithm !== ARGON2ID) {
        fail(`unsupported KDF algorithm ${header.kdfAlgorithm}`);
    }

    if (
        header.kdfParameters === null ||
        typeof header.kdfParameters !== "object"
    ) {
        throw new TypeError(
            "PocketVault KDF parameters are required."
        );
    }

    const {
        memoryKiB,
        iterations,
        parallelism
    } = header.kdfParameters;

    if (
        !Number.isInteger(memoryKiB) ||
        memoryKiB < MINIMUM_MEMORY_KIB ||
        memoryKiB > MAXIMUM_MEMORY_KIB
    ) {
        fail("KDF memory cost is outside the supported safety bounds");
    }

    if (
        !Number.isInteger(iterations) ||
        iterations < MINIMUM_ITERATIONS ||
        iterations > MAXIMUM_ITERATIONS
    ) {
        fail("KDF iteration count is outside the supported safety bounds");
    }

    if (
        !Number.isInteger(parallelism) ||
        parallelism < MINIMUM_PARALLELISM ||
        parallelism > MAXIMUM_PARALLELISM
    ) {
        fail("KDF parallelism is outside the supported safety bounds");
    }

    if (memoryKiB < 8 * parallelism) {
        fail("Argon2 requires at least 8 KiB per lane");
    }

    if (header.salt.length !== SALT_SIZE) {
        fail(`salt must be exactly ${SALT_SIZE} bytes`);
    }
}

export function validateVaultHeader(header) {
    validateContextFields(header);

    requireUint8Array(header.vaultKeyId);
    requireUint8Array(header.wrappedVaultKey);

    if (header.vaultKeyId.length !== 16) {
        fail("vault key identifier must be exactly 16 bytes");
    }

    if (header.vaultKeyId.every(value => value === 0)) {
        fail("vault key identifier is empty");
    }

    if (header.wrappedVaultKey.length === 0) {
        fail("wrapped vault key is empty");
    }

    return true;
}

export function createVaultHeaderContext(header) {
    validateContextFields(header);

    const {
        memoryKiB,
        iterations,
        parallelism
    } = header.kdfParameters;

    const result = new Uint8Array(CONTEXT_SIZE);

    result.set(MAGIC, 0);
    result[4] = header.formatVersion;

    const view = new DataView(result.buffer);

    view.setUint32(5, header.schemaVersion, false);
    result.set(header.vaultId, 9);

    result[25] = header.kdfAlgorithm;

    view.setInt32(26, memoryKiB, false);
    view.setInt32(30, iterations, false);
    view.setInt32(34, parallelism, false);

    result.set(header.salt, 38);
    result[54] = WRAPPED_VAULT_KEY_PURPOSE;

    return result;
}

export function parseVaultHeaderContext(bytes) {
    requireUint8Array(bytes);

    if (bytes.length !== CONTEXT_SIZE) {
        fail(`length must be exactly ${CONTEXT_SIZE} bytes`);
    }

    if (!bytesEqualAt(bytes, MAGIC, 0)) {
        fail("magic is not PVHC");
    }

    const formatVersion = bytes[4];

    if (formatVersion !== CURRENT_FORMAT_VERSION) {
        fail(`unsupported format version ${formatVersion}`);
    }

    const schemaVersion = readUint32BE(bytes, 5);

    if (schemaVersion > SUPPORTED_SCHEMA_VERSION) {
        fail(`schema version ${schemaVersion} is newer than supported`);
    }

    if (schemaVersion < MINIMUM_SCHEMA_VERSION) {
        fail(`unsupported schema version ${schemaVersion}`);
    }

    const vaultId = bytes.slice(9, 25);

    if (vaultId.every(value => value === 0)) {
        fail("vault identifier is empty");
    }

    const kdfAlgorithm = bytes[25];

    if (kdfAlgorithm !== ARGON2ID) {
        fail(`unsupported KDF algorithm ${kdfAlgorithm}`);
    }

    const memoryKiB = readInt32BE(bytes, 26);
    const iterations = readInt32BE(bytes, 30);
    const parallelism = readInt32BE(bytes, 34);

    if (
        memoryKiB < MINIMUM_MEMORY_KIB ||
        memoryKiB > MAXIMUM_MEMORY_KIB
    ) {
        fail("KDF memory cost is outside the supported safety bounds");
    }

    if (
        iterations < MINIMUM_ITERATIONS ||
        iterations > MAXIMUM_ITERATIONS
    ) {
        fail("KDF iteration count is outside the supported safety bounds");
    }

    if (
        parallelism < MINIMUM_PARALLELISM ||
        parallelism > MAXIMUM_PARALLELISM
    ) {
        fail("KDF parallelism is outside the supported safety bounds");
    }

    if (memoryKiB < 8 * parallelism) {
        fail("Argon2 requires at least 8 KiB per lane");
    }

    const salt = bytes.slice(38, 38 + SALT_SIZE);
    const purpose = bytes[54];

    if (purpose !== WRAPPED_VAULT_KEY_PURPOSE) {
        fail(`unexpected purpose ${purpose}`);
    }

    return Object.freeze({
        formatVersion,
        schemaVersion,
        vaultId,
        kdfAlgorithm,

        kdfParameters: Object.freeze({
            memoryKiB,
            iterations,
            parallelism
        }),

        salt,
        purpose
    });
}