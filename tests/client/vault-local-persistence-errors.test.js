// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { localVaultErrorMessage, VaultLocalPersistenceUnavailableError, VaultLocalPersistenceQuotaError, VaultLocalPersistenceCorruptError, VaultLocalPersistenceConflictError } from "../../src/PocketVault.Web/Client/security/vault-local-persistence-errors.js";

test("local persistence errors map to fixed, non-sensitive messages", () => {
    for (const [error, expected] of [
        [new VaultLocalPersistenceUnavailableError(), "O armazenamento local não está disponível. Os dados não foram alterados."],
        [new VaultLocalPersistenceQuotaError(), "O armazenamento do browser está cheio. As alterações não foram guardadas."],
        [new VaultLocalPersistenceCorruptError(), "Os dados locais não puderam ser lidos com segurança. Não foram substituídos."],
        [new VaultLocalPersistenceConflictError(), "Isto foi alterado noutro sítio entretanto. Fecha e abre de novo para veres a versão atual."]
    ]) {
        error.message += " raw-secret-value";
        assert.equal(localVaultErrorMessage(error), expected);
        assert.equal(localVaultErrorMessage(error).includes("raw-secret-value"), false);
    }
    assert.equal(localVaultErrorMessage(new Error("unknown")), null);
});

test("coordinator uses local-only error mapping at unlock and mutation boundaries", async () => {
    const { readFile } = await import("node:fs/promises");
    const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    assert.ok(source.includes("localVaultErrorMessage(error)"));
    assert.ok(source.includes('(localMode ? localVaultErrorMessage(error) : null) ?? "Não foi possível desbloquear o cofre."'));
    assert.ok(source.includes("localMessage ?? (error instanceof VaultRecordConflictError"));
});
