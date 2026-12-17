// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const MASTER_KEY_SIZE = 32;
const VAULT_KEY_SIZE = 32;
const TAG_LENGTH_BITS = 128;

function requireBytes(value, name, length = null) {
    if (!(value instanceof Uint8Array)) {
        throw new TypeError(`${name} must be a Uint8Array.`);
    }

    if (length !== null && value.length !== length) {
        throw new TypeError(
            `${name} must be exactly ${length} bytes.`
        );
    }
}

function requirePreparedEnvelope(value) {
    if (value === null || typeof value !== "object") {
        throw new TypeError(
            "PocketVault parsed wrapped vault key envelope is required."
        );
    }

    requireBytes(value.aad, "Wrapped vault key AAD", 66);
    requireBytes(value.nonce, "Wrapped vault key nonce", 12);
    requireBytes(value.ciphertext, "Wrapped vault key ciphertext");
    requireBytes(value.tag, "Wrapped vault key tag", 16);

    if (value.ciphertext.length !== VAULT_KEY_SIZE) {
        throw new TypeError(
            `Wrapped vault key ciphertext must be exactly ${VAULT_KEY_SIZE} bytes.`
        );
    }
}

export async function unwrapVaultKey(
    masterKey,
    additionalAuthenticatedData,
    wrappedVaultKeyEnvelope
) {
    requireBytes(
        masterKey,
        "PocketVault master key",
        MASTER_KEY_SIZE
    );

    requireBytes(
        additionalAuthenticatedData,
        "PocketVault vault header context"
    );

    requirePreparedEnvelope(wrappedVaultKeyEnvelope);

    const authenticatedData = new Uint8Array(
        wrappedVaultKeyEnvelope.aad.length +
        additionalAuthenticatedData.length
    );

    const encrypted = new Uint8Array(
        wrappedVaultKeyEnvelope.ciphertext.length +
        wrappedVaultKeyEnvelope.tag.length
    );

    let decrypted = null;

    try {
        authenticatedData.set(
            wrappedVaultKeyEnvelope.aad,
            0
        );

        authenticatedData.set(
            additionalAuthenticatedData,
            wrappedVaultKeyEnvelope.aad.length
        );

        encrypted.set(
            wrappedVaultKeyEnvelope.ciphertext,
            0
        );

        encrypted.set(
            wrappedVaultKeyEnvelope.tag,
            wrappedVaultKeyEnvelope.ciphertext.length
        );

        const cryptoKey = await crypto.subtle.importKey(
            "raw",
            masterKey,
            {
                name: "AES-GCM"
            },
            false,
            ["decrypt"]
        );

        const plaintext = await crypto.subtle.decrypt(
            {
                name: "AES-GCM",
                iv: wrappedVaultKeyEnvelope.nonce,
                additionalData: authenticatedData,
                tagLength: TAG_LENGTH_BITS
            },
            cryptoKey,
            encrypted
        );

        decrypted = new Uint8Array(plaintext);

        if (decrypted.length !== VAULT_KEY_SIZE) {
            throw new Error(
                "Invalid PocketVault unwrapped vault key length."
            );
        }

        return decrypted;
    } catch (error) {
        if (decrypted instanceof Uint8Array) {
            decrypted.fill(0);
        }

        throw error;
    } finally {
        authenticatedData.fill(0);
        encrypted.fill(0);
    }
}
