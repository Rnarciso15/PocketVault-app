// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    EnvelopePurpose,
    parseEnvelope
} from "../envelopes/envelope.js";

import {
    createVaultHeaderContext,
    parseVaultHeaderContext,
    validateVaultHeader
} from "./vault-header-context.js";

import {
    validateWrappedVaultKeyContext
} from "../keys/wrapped-vault-key-context.js";

const WRAPPED_VAULT_KEY_BINDING_VERSION = 1;
const VAULT_KEY_SIZE = 32;
const ENVELOPE_HEADER_SIZE = 66;
const NONCE_SIZE = 12;
const TAG_SIZE = 16;
const VAULT_HEADER_FORMAT_VERSION = 2;
const VAULT_HEADER_SCHEMA_VERSION = 1;
const ARGON2ID = 1;
const DEFAULT_KDF_PARAMETERS = Object.freeze({ memoryKiB: 256 * 1024, iterations: 3, parallelism: 4 });

export function prepareVaultHeaderForUnlock(header) {
    validateVaultHeader(header);

    const additionalAuthenticatedData =
        createVaultHeaderContext(header);

    const headerContext =
        parseVaultHeaderContext(additionalAuthenticatedData);

    const wrappedVaultKeyEnvelope =
        parseEnvelope(
            header.wrappedVaultKey,
            {
                purpose: EnvelopePurpose.WrappedVaultKey,
                bindingVersion:
                    WRAPPED_VAULT_KEY_BINDING_VERSION
            }
        );

    validateWrappedVaultKeyContext(
        {
            vaultId: header.vaultId,
            vaultKeyId: header.vaultKeyId
        },
        headerContext,
        wrappedVaultKeyEnvelope
    );

    return Object.freeze({
        additionalAuthenticatedData,
        headerContext,
        wrappedVaultKeyEnvelope
    });
}

/// Cria no browser o primeiro cabeçalho cifrado usando o formato e os limites Argon2id existentes.
export async function createInitialVaultHeader(password, vaultId, deriveMasterKey) {
    if (typeof password !== "string" || password.length === 0 || typeof deriveMasterKey !== "function") {
        throw new TypeError("PocketVault initial vault credentials are invalid.");
    }
    if (!(vaultId instanceof Uint8Array) || vaultId.length !== 16 || vaultId.every(value => value === 0)) {
        throw new TypeError("PocketVault initial vault identifier is invalid.");
    }

    let passwordBytes = null;
    let masterKey = null;
    let vaultKey = null;
    let additionalAuthenticatedData = null;
    let authenticatedData = null;
    let nonce = null;
    let encrypted = null;
    try {
        const salt = crypto.getRandomValues(new Uint8Array(16));
        const vaultKeyId = crypto.getRandomValues(new Uint8Array(16));
        if (vaultKeyId.every(value => value === 0)) throw new Error("PocketVault random identifier is invalid.");

        const header = {
            formatVersion: VAULT_HEADER_FORMAT_VERSION,
            schemaVersion: VAULT_HEADER_SCHEMA_VERSION,
            vaultId: vaultId.slice(),
            kdfAlgorithm: ARGON2ID,
            kdfParameters: DEFAULT_KDF_PARAMETERS,
            salt,
            vaultKeyId,
            wrappedVaultKey: new Uint8Array(1)
        };
        additionalAuthenticatedData = createVaultHeaderContext(header);
        passwordBytes = new TextEncoder().encode(password);
        masterKey = await deriveMasterKey(passwordBytes, salt, DEFAULT_KDF_PARAMETERS);
        if (!(masterKey instanceof Uint8Array) || masterKey.length !== VAULT_KEY_SIZE) {
            throw new TypeError("PocketVault master key derivation returned an invalid key.");
        }
        vaultKey = crypto.getRandomValues(new Uint8Array(VAULT_KEY_SIZE));
        nonce = crypto.getRandomValues(new Uint8Array(NONCE_SIZE));

        const envelopeHeader = new Uint8Array(ENVELOPE_HEADER_SIZE);
        envelopeHeader.set([0x50, 0x56, 0x4c, 0x54, 2, 1, 1, 0]);
        envelopeHeader.set(vaultKeyId, 8);
        const envelopeView = new DataView(envelopeHeader.buffer);
        envelopeView.setUint32(24, WRAPPED_VAULT_KEY_BINDING_VERSION, false);
        envelopeHeader.set(vaultId, 28);
        envelopeHeader[44] = NONCE_SIZE;
        envelopeHeader[45] = TAG_SIZE;
        envelopeView.setUint32(46, VAULT_KEY_SIZE, false);
        envelopeHeader.set(vaultId, 50);

        authenticatedData = new Uint8Array(envelopeHeader.length + additionalAuthenticatedData.length);
        authenticatedData.set(envelopeHeader);
        authenticatedData.set(additionalAuthenticatedData, envelopeHeader.length);

        const cryptoKey = await crypto.subtle.importKey("raw", masterKey, { name: "AES-GCM" }, false, ["encrypt"]);
        encrypted = new Uint8Array(await crypto.subtle.encrypt({
            name: "AES-GCM",
            iv: nonce,
            additionalData: authenticatedData,
            tagLength: TAG_SIZE * 8
        }, cryptoKey, vaultKey));
        if (encrypted.length !== VAULT_KEY_SIZE + TAG_SIZE) throw new Error("PocketVault wrapped key result is invalid.");

        const wrappedVaultKey = new Uint8Array(ENVELOPE_HEADER_SIZE + NONCE_SIZE + encrypted.length);
        wrappedVaultKey.set(envelopeHeader);
        wrappedVaultKey.set(nonce, ENVELOPE_HEADER_SIZE);
        wrappedVaultKey.set(encrypted, ENVELOPE_HEADER_SIZE + NONCE_SIZE);
        const result = { ...header, wrappedVaultKey };
        validateVaultHeader(result);
        return Object.freeze(result);
    } finally {
        if (passwordBytes instanceof Uint8Array) passwordBytes.fill(0);
        if (masterKey instanceof Uint8Array) masterKey.fill(0);
        if (vaultKey instanceof Uint8Array) vaultKey.fill(0);
        if (additionalAuthenticatedData instanceof Uint8Array) additionalAuthenticatedData.fill(0);
        if (authenticatedData instanceof Uint8Array) authenticatedData.fill(0);
        if (nonce instanceof Uint8Array) nonce.fill(0);
        if (encrypted instanceof Uint8Array) encrypted.fill(0);
    }
}
