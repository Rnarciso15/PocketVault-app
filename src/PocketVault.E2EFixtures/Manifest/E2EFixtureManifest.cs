// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.E2EFixtures.Manifest;

public sealed record E2EFixtureManifest(
    int ManifestVersion,
    Guid FixtureId,
    string Source,
    bool Synthetic,
    DateTimeOffset GeneratedAtUtc,
    string BackupKind,
    string BackupFile,
    string BackupSha256,
    Guid VaultId,
    byte VaultFormatVersion,
    uint VaultSchemaVersion,
    string WrappedVaultKeySha256,
    string EncryptedRecordsSha256);

public sealed class E2EFixtureFormatException : Exception
{
    public E2EFixtureFormatException() : base("O manifesto do fixture E2E não é válido ou não é suportado.") { }
}

public sealed class E2EFixtureVerificationException : Exception
{
    public E2EFixtureVerificationException() : base("A verificação do fixture E2E falhou.") { }
}
