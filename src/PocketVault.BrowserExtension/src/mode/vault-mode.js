// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export const VaultMode = Object.freeze({ WEB: "WEB", DESKTOP: "DESKTOP" });

export function normalizeVaultMode(value) {
    return value === VaultMode.DESKTOP ? VaultMode.DESKTOP : VaultMode.WEB;
}

// O modo Desktop permanece indisponível até existir uma ligação local autenticada; o transporte não está escolhido.
export function availableVaultModes() {
    return Object.freeze({ web: true, desktop: false });
}

export function createVaultModeStore({ storage }) {
    if (!storage?.local) throw new TypeError("LOCAL_STORAGE_UNAVAILABLE");
    return Object.freeze({
        async get() {
            return normalizeVaultMode((await storage.local.get("vaultMode")).vaultMode);
        },
        async select(mode) {
            const normalized = normalizeVaultMode(mode);
            if (normalized === VaultMode.DESKTOP && !availableVaultModes().desktop) throw new Error("DESKTOP_MODE_UNAVAILABLE");
            await storage.local.set({ vaultMode: normalized });
            return normalized;
        }
    });
}
