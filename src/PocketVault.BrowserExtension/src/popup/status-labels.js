// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { t } from "../i18n/i18n.js";

const accountLabels = new Map([
    ["AUTHENTICATED", "accountAuthenticated"],
    ["SIGNED_OUT", "accountSignedOut"]
]);

const vaultLabels = new Map([
    ["LOCKED", "vaultLocked"],
    ["UNLOCKING", "vaultUnlocking"],
    ["UNLOCKED", "vaultUnlocked"]
]);

export function accountStatusLabel(state) {
    return t(accountLabels.get(state) ?? "accountUnknown");
}

export function vaultStatusLabel(state) {
    return t(vaultLabels.get(state) ?? "vaultUnknown");
}
