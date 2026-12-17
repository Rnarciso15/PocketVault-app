// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { unlockVaultInBrowser as unlock } from "@pocketvault/browser-core/sessions/browser-unlock";
import { deriveMasterKey } from "./argon2id-loader.js";
import { createInitialVaultHeader as createHeader } from "@pocketvault/browser-core/headers/vault-header";

export { BrowserUnlockError } from "@pocketvault/browser-core/sessions/browser-unlock";

// A composição Web fornece o carregador local, sem duplicar o fluxo criptográfico.
export function unlockVaultInBrowser(password, header) {
    return unlock(password, header, deriveMasterKey);
}

export function createInitialVaultHeader(password, vaultId) {
    return createHeader(password, vaultId, deriveMasterKey);
}
