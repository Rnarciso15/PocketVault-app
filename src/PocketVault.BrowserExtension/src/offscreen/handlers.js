// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export function createOffscreenSessionHandlers({ session, setGeneration, autofill }) {
    return {
        SYNC_LOCKED_GENERATION: message => {
            if (!session.adoptGeneration(message.generation)) return { ok: false, state: "UNLOCKED" };
            setGeneration(message.generation);
            return { ok: true, state: "LOCKED", generation: message.generation };
        },
        PREPARE_VAULT_UNLOCK: message => {
            setGeneration(message.generation);
            return session.prepareVaultUnlock(message);
        },
        CANCEL_PREPARED_UNLOCK: message => session.cancelPreparedUnlock(message),
        UNLOCK_VAULT: message => session.unlockPreparedVault(message),
        LOCK_VAULT: message => {
            setGeneration(message.generation);
            autofill?.invalidate();
            return session.lockVault(message);
        },
        GET_VAULT_STATUS: () => ({ ...session.getVaultStatus(), vaultId: session.getVaultId?.() ?? null }),
        FIND_MATCHING_ENTRIES: async message => {
            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");
            return autofill.findMatchingEntries(message);
        },
        GET_CREDENTIAL_FOR_FILL: async message => {
            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");
            return autofill.getCredentialForFill(message);
        },
        PREPARE_CREDENTIAL_PASSWORD_COPY: async message => {
            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");
            return autofill.prepareCredentialPasswordCopy(message);
        },
        SEARCH_ENTRIES: async message => {
            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");
            return autofill.searchEntries(message);
        },
        PREPARE_SEARCH_PASSWORD_COPY: async message => {
            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");
            return autofill.prepareSearchPasswordCopy(message);
        },
        COMPARE_SAVE_CANDIDATE: async message => {
            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");
            return autofill.compareSaveCandidate(message);
        },
        ENCRYPT_SAVE_CANDIDATE: async message => {
            if (session.getVaultId() !== message.vaultId.toLowerCase()) throw new Error("VAULT_NOT_SELECTED");
            return autofill.encryptSaveCandidate(message);
        },
        COMMIT_CREDENTIAL_PASSWORD_COPY: message => ({ copied: autofill.commitCredentialPasswordCopy(message) }),
        CANCEL_CREDENTIAL_PASSWORD_COPY: message => { autofill.cancelCredentialPasswordCopy(message); return { ok: true }; }
    };
}
