// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

/// <summary>
/// ADR-0062, Fase 0, no SQLite real: edição local e as duas resoluções de conflito de sincronização
/// (manter a minha / manter ambas) não apagam os membros desconhecidos do payload. Só dados sintéticos.
/// </summary>
public sealed class EntryUnknownMembersSyncTests : IDisposable
{
    private const string FutureMembers = ",\"icon\":{\"v\":1,\"png\":\"iVBORw0KGgo\"},\"future\":[1,2.50,\"x\"]";

    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests",
        Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalEditAndBothConflictResolutionsKeepTheUnknownMembers(bool keepBoth)
    {
        Directory.CreateDirectory(_directory);
        var firstPath = Path.Combine(_directory, "a.db");
        var secondPath = Path.Combine(_directory, "b.db");
        var password = "synthetic unknown-members password"u8.ToArray();
        try
        {
            var firstRepository = new SqliteVaultRepository(firstPath);
            var firstService = new VaultService(firstRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstService.CreateAsync(password);
            LoginEntry shared;
            using (var access = await firstService.OpenAsync(password))
            {
                shared = await firstService.CreateEntryAsync(access, new LoginEntry(Guid.Empty, "base comum", "u@example.test",
                    "synthetic-P4ss", "https://atlas.example.test", "", null, [], false, 0));
                // Simula uma versão futura: o mesmo registo, com membros que esta versão não conhece.
                await WriteFutureAsync(firstRepository, access, shared);
                shared = (await firstService.ReadEntryAsync(access, shared.Id))!;
            }

            File.Copy(firstPath, secondPath);
            var secondRepository = new SqliteVaultRepository(secondPath);
            var secondService = new VaultService(secondRepository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await firstRepository.MigrateToSyncSchemaAsync();
            await secondRepository.MigrateToSyncSchemaAsync();

            using (var access = await firstService.OpenAsync(password))
                await firstService.UpdateEntryAsync(access, shared with { Name = "versão local" });
            using (var access = await secondService.OpenAsync(password))
                await secondService.UpdateEntryAsync(access, shared with { Name = "versão remota" });

            var localIntent = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            using (var access = await firstService.OpenAsync(password))
                Assert.Contains(FutureMembers, Open(access, localIntent.Envelope!), StringComparison.Ordinal);

            var remote = (await secondRepository.ReadEntryAsync(shared.Id))!;
            await firstRepository.MarkSyncIntentAsync(localIntent.OperationId, SyncOutboxState.Conflict);
            await firstRepository.ApplyRemoteSyncBatchAsync(new SyncRemoteApplyBatch(1,
                [new SyncRemoteMutation(VaultRecordType.Entry, remote.EntryId, remote.Revision, remote.Envelope, false)]));

            await using (var sessions = new VaultSessionManager(firstService))
            {
                var session = await sessions.UnlockAsync(password);
                var resolver = new EntrySyncConflictResolutionService(firstRepository, firstService);
                if (keepBoth) await resolver.KeepBothAsync(session, localIntent.OperationId);
                else await resolver.KeepLocalAsync(session, localIntent.OperationId);
                await sessions.LockAsync();
            }

            var pending = Assert.Single(await firstRepository.ReadSyncOutboxAsync());
            using var reopened = await firstService.OpenAsync(password);
            Assert.Contains(FutureMembers, Open(reopened, pending.Envelope!), StringComparison.Ordinal);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private static async Task WriteFutureAsync(SqliteVaultRepository repository, VaultAccess access, LoginEntry entry)
    {
        var stored = (await repository.ReadEntryAsync(entry.Id))!;
        var json = "{\"id\":\"" + entry.Id + "\",\"name\":\"base comum\",\"username\":\"u@example.test\",\"password\":\"synthetic-P4ss\"," +
            "\"url\":\"https://atlas.example.test\",\"notes\":\"\",\"category\":null,\"tags\":[],\"isFavorite\":false,\"pad\":\"\"" + FutureMembers + "}";
        var context = new EnvelopeContext(EnvelopePurpose.VaultEntry, access.Header.VaultKeyId, VaultEnvelopeBinding.Version,
            entry.Id, access.Header.VaultId);
        var envelope = CryptoEnvelopeCodec.Serialize(new AesGcmCryptoService().Encrypt(Encoding.UTF8.GetBytes(json), access.VaultKey, context));
        Assert.True(await repository.UpdateEntryAsync(new EncryptedEntry(entry.Id, stored.Revision, envelope), stored.Revision));
    }

    private static string Open(VaultAccess access, byte[] envelope) =>
        Encoding.UTF8.GetString(new AesGcmCryptoService().Decrypt(
            CryptoEnvelopeCodec.Deserialize(envelope, access.Header.VaultId), access.VaultKey));

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) TestDirectory.Delete(_directory); } catch (IOException) { }
    }
}
