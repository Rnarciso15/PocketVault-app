// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { VaultRecordConflictError } from "./vault-records-transport.js";

export class VaultLocalPersistenceUnavailableError extends Error {
    constructor() { super("Local vault storage is unavailable."); this.name = "VaultLocalPersistenceUnavailableError"; }
}

export class VaultLocalPersistenceQuotaError extends Error {
    constructor() { super("Local vault storage is full."); this.name = "VaultLocalPersistenceQuotaError"; }
}

export class VaultLocalPersistenceCorruptError extends Error {
    constructor() { super("Local vault storage could not be read safely."); this.name = "VaultLocalPersistenceCorruptError"; }
}

export class VaultLocalPersistenceConflictError extends VaultRecordConflictError {
    constructor() { super(); this.name = "VaultLocalPersistenceConflictError"; }
}

export function localVaultErrorMessage(error) {
    switch (error?.name) {
        case "VaultLocalPersistenceUnavailableError": return "O armazenamento local não está disponível. Os dados não foram alterados.";
        case "VaultLocalPersistenceQuotaError": return "O armazenamento do browser está cheio. As alterações não foram guardadas.";
        case "VaultLocalPersistenceCorruptError": return "Os dados locais não puderam ser lidos com segurança. Não foram substituídos.";
        case "VaultLocalPersistenceConflictError": return "Isto foi alterado noutro sítio entretanto. Fecha e abre de novo para veres a versão atual.";
        default: return null;
    }
}
