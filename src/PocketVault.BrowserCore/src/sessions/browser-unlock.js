// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    prepareVaultHeaderForUnlock
} from "../headers/vault-header.js";

import {
    unwrapVaultKey
} from "../keys/wrapped-vault-key.js";

export class BrowserUnlockError extends Error {
    constructor() {
        super("Unable to unlock the vault.");
        this.name = "BrowserUnlockError";
    }
}

function requirePassword(password) {
    if (typeof password !== "string") {
        throw new TypeError("Password must be a string.");
    }

    if (password.length === 0) {
        throw new TypeError("Password must not be empty.");
    }
}

export async function unlockVaultInBrowser(
    password,
    header,
    deriveMasterKey
) {
    let passwordBytes = null;
    let masterKey = null;

    try {
        requirePassword(password);

        const prepared =
            prepareVaultHeaderForUnlock(header);

        passwordBytes =
            new TextEncoder().encode(password);

        masterKey = await deriveMasterKey(
            passwordBytes,
            header.salt,
            header.kdfParameters
        );

        const vaultKey = await unwrapVaultKey(
            masterKey,
            prepared.additionalAuthenticatedData,
            prepared.wrappedVaultKeyEnvelope
        );

        return vaultKey;
    }
    catch {
        throw new BrowserUnlockError();
    }
    finally {
        if (passwordBytes instanceof Uint8Array) {
            passwordBytes.fill(0);
        }

        if (masterKey instanceof Uint8Array) {
            masterKey.fill(0);
        }
    }
}
