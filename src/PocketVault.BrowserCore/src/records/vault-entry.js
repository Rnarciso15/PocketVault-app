// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const VAULT_KEY_SIZE = 32;
const ENVELOPE_AAD_SIZE = 66;
const NONCE_SIZE = 12;
const TAG_SIZE = 16;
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
            "PocketVault parsed vault entry envelope is required."
        );
    }

    requireBytes(
        value.aad,
        "Vault entry AAD",
        ENVELOPE_AAD_SIZE
    );

    requireBytes(
        value.nonce,
        "Vault entry nonce",
        NONCE_SIZE
    );

    requireBytes(
        value.ciphertext,
        "Vault entry ciphertext"
    );

    requireBytes(
        value.tag,
        "Vault entry tag",
        TAG_SIZE
    );

    if (value.ciphertext.length === 0) {
        throw new TypeError(
            "Vault entry ciphertext must not be empty."
        );
    }
}

export async function decryptVaultEntry(
    vaultKey,
    vaultEntryEnvelope
) {
    requireBytes(
        vaultKey,
        "PocketVault vault key",
        VAULT_KEY_SIZE
    );

    const cryptoKey = await crypto.subtle.importKey(
            "raw",
            vaultKey,
            {
                name: "AES-GCM"
            },
            false,
            ["decrypt"]
        );

    return await decryptVaultEntryWithCryptoKey(
        cryptoKey,
        vaultEntryEnvelope
    );
}

// This is an internal-use crypto primitive for BrowserVaultSession. Consumers must
// receive semantic operations from that session, never the CryptoKey itself.
export async function decryptVaultEntryWithCryptoKey(
    cryptoKey,
    vaultEntryEnvelope
) {
    requirePreparedEnvelope(vaultEntryEnvelope);

    const encrypted = new Uint8Array(
        vaultEntryEnvelope.ciphertext.length +
        vaultEntryEnvelope.tag.length
    );

    let plaintext = null;

    try {
        encrypted.set(
            vaultEntryEnvelope.ciphertext,
            0
        );

        encrypted.set(
            vaultEntryEnvelope.tag,
            vaultEntryEnvelope.ciphertext.length
        );

        const decrypted = await crypto.subtle.decrypt(
            {
                name: "AES-GCM",
                iv: vaultEntryEnvelope.nonce,
                additionalData: vaultEntryEnvelope.aad,
                tagLength: TAG_LENGTH_BITS
            },
            cryptoKey,
            encrypted
        );

        plaintext = new Uint8Array(decrypted);

        if (plaintext.length === 0) {
            throw new Error(
                "Invalid PocketVault vault entry plaintext."
            );
        }

        return plaintext;
    } catch (error) {
        if (plaintext instanceof Uint8Array) {
            plaintext.fill(0);
        }

        throw error;
    } finally {
        encrypted.fill(0);
    }
}
