// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// O que o ficheiro deixa de dizer a quem tem a pen e não tem a password (ADR-0014).
/// </summary>
public sealed class VaultMetadataPrivacyTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task EnvelopeSizesAreQuantisedInsteadOfTrackingTheContent()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("padding.db");
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            // Vinte notas de comprimentos muito diferentes. Sem enchimento, dariam perto de
            // vinte tamanhos distintos e o tamanho de cada envelope denunciava a nota.
            var sizes = new List<int>();
            for (var index = 0; index < 20; index++)
            {
                var created = await service.CreateEntryAsync(access, Entry($"Conta {index}", new string('n', index * 9)));
                sizes.Add((await repository.ReadEntryAsync(created.Id))!.Envelope.Length);
            }

            var distinct = sizes.Distinct().Count();
            Assert.True(distinct <= 3, $"Esperava tamanhos quantizados; obtive {distinct} distintos em 20 entradas.");
            Assert.True(sizes.Distinct().Count() < sizes.Count, "Nenhum par partilhou tamanho: o enchimento não está a agrupar.");
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }
    [Fact]
    public async Task RevisionsDoNotCountHowManyTimesAnEntryChanged()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, service) = CreateVault("revisions.db");
            await service.CreateAsync(password);
            using var access = await service.OpenAsync(password);

            var entry = await service.CreateEntryAsync(access, Entry("Conta"));
            var seen = new List<long> { entry.Revision };
            for (var index = 0; index < 5; index++)
            {
                entry = await service.UpdateEntryAsync(access, entry with { Name = $"Conta {index}" });
                seen.Add(entry.Revision);
            }

            Assert.Equal(seen.Count, seen.Distinct().Count());
            Assert.All(seen, revision => Assert.InRange(revision, 1L, 1L << 62));
            // O que interessa: não é uma contagem. Seis edições não produzem 1..6.
            Assert.False(seen.Zip(seen.Skip(1)).All(pair => pair.Second == pair.First + 1),
                "As revisões continuam sequenciais e ainda contam as edições.");
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task TheLegacySettingsFileIsImportedOnceAndDeleted()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("settings.db");
            var derivation = new Argon2idKeyDerivationService();
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(password);
            var security = new VaultSecurityService(repository, derivation, new AesGcmCryptoService(), new MfaKeyDerivationService(), new RecoveryKeyService());
            await security.CreateAsync(header, derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize), access.VaultKey.ToArray());

            var legacy = Path.Combine(_directory, "security.json");
            await File.WriteAllTextAsync(legacy, """{"Minutes":30,"LockOnMinimize":true}""");
            var sessions = new VaultSessionManager(service);
            await using var session = await sessions.UnlockAsync(password);
            var store = new VaultSecuritySettingsStore(repository, security, () => session, new PocketVault.Infrastructure.Security.JsonLegacySecuritySettingsFile(legacy));

            var loaded = await store.LoadAsync();

            Assert.Equal(30, loaded.Minutes);
            Assert.True(loaded.LockOnMinimize);
            // Copiar e deixar o original seria fazer o trabalho e manter a fuga.
            Assert.False(File.Exists(legacy), "O ficheiro em claro devia ter desaparecido depois de migrado.");

            // E a segunda leitura vem do cofre, sem ficheiro nenhum a existir.
            var again = await store.LoadAsync();
            Assert.Equal(30, again.Minutes);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task TheLockTimeoutIsNotReadableInTheMetadataBlock()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (repository, service) = CreateVault("timeout.db");
            var derivation = new Argon2idKeyDerivationService();
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(password);
            var security = new VaultSecurityService(repository, derivation, new AesGcmCryptoService(), new MfaKeyDerivationService(), new RecoveryKeyService());
            await security.CreateAsync(header, derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize), access.VaultKey.ToArray());

            await security.WritePrivateAsync(header, access.VaultKey.ToArray(),
                new VaultPrivateMetadata(AutoLock: new AutoLockSettings(30, true)));

            var clear = Encoding.UTF8.GetString(Metadata(Path.Combine(_directory, "timeout.db")));
            Assert.DoesNotContain("LockOnMinimize", clear, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Minutes", clear, StringComparison.OrdinalIgnoreCase);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private static byte[] Metadata(string path)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + path + ";Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT metadata FROM vault_security WHERE singleton = 1;";
        return (byte[])command.ExecuteScalar()!;
    }

    private (SqliteVaultRepository Repository, VaultService Service) CreateVault(string name)
    {
        Directory.CreateDirectory(_directory);
        var repository = new SqliteVaultRepository(Path.Combine(_directory, name));
        return (repository, new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService()));
    }

    private static LoginEntry Entry(string name, string notes = "") =>
        new(Guid.Empty, name, "synthetic@example.test", "synthetic-password", "https://example.test", notes, null, [], false, 0);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }
}
