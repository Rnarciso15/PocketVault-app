// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Replica;
using PocketVault.WebDevelopmentReplica;
using PocketVault.WebReplicaImport;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// O <c>--verify</c> do importador serve à rotina de backup e ao ensaio de restauro: diz se uma cópia da réplica é
/// uma que o site serviria, sem abrir o cofre e sem mostrar conteúdo.
/// </summary>
public sealed class ReplicaVerifyTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PocketVault-ReplicaVerify-{Guid.NewGuid():N}");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_Valid_Replica_Reports_Its_Vault_And_Counts_Only()
    {
        var path = Path.Combine(_directory, "vault.json");
        await File.WriteAllBytesAsync(path, await DevelopmentReplicaGenerator.GenerateJsonAsync());

        var result = await WebReplicaImporter.VerifyAsync(path);

        Assert.NotEqual(Guid.Empty, result.VaultId);
        Assert.Equal(DevelopmentReplicaGenerator.ExpectedEntryCount, result.Entries);
        Assert.Equal(DevelopmentReplicaGenerator.ExpectedNoteCount, result.Notes);
    }

    [Fact]
    public async Task A_Truncated_Replica_Is_Not_One_The_Site_Would_Serve()
    {
        var bytes = await DevelopmentReplicaGenerator.GenerateJsonAsync();
        var path = Path.Combine(_directory, "truncated.json");
        await File.WriteAllBytesAsync(path, bytes.AsMemory(0, bytes.Length / 2).ToArray());

        await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(() => WebReplicaImporter.VerifyAsync(path));
    }

    [Fact]
    public async Task A_Missing_File_Is_Refused_Without_Reading_Anything()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => WebReplicaImporter.VerifyAsync(Path.Combine(_directory, "missing.json")));
    }
}
