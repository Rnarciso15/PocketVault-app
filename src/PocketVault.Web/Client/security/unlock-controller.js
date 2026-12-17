// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import {
    unlockVaultInBrowser
} from "./browser-unlock.js";

function requirePasswordInput(passwordInput) {
    if (
        !passwordInput ||
        typeof passwordInput.value !== "string"
    ) {
        throw new TypeError("Password input is invalid.");
    }
}

export async function unlockFromPasswordInput(
    passwordInput,
    header
) {
    requirePasswordInput(passwordInput);

    const password = passwordInput.value;

    passwordInput.value = "";

    return await unlockVaultInBrowser(
        password,
        header
    );
}
