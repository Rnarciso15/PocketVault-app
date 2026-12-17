// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Backups;

public sealed partial class VaultRestoreSession
{
    /// <summary>
    /// Apaga o conteúdo que o cofre que acabou de aterrar não referencia.
    /// </summary>
    /// <remarks>
    /// Uma falha aqui não desfaz nada: o restauro já está feito e coerente, e o que fica é
    /// espaço por recuperar. Devolver zero e seguir é a resposta certa — lançar transformaria
    /// arrumação falhada em restauro falhado, e o utilizador tentaria repetir o que já aconteceu.
    /// </remarks>
    private int ReclaimUnreferencedContent()
    {
        try
        {
            var store = new DocumentContentStore(_service.ContentRoot, _service.Crypto);
            // Completa por construção (leitura decifrada de todas as linhas, a mesma do plano).
            var referenced = DocumentReferenceSnapshot.FromCompleteListing(_documents.Select(document => document.ContentId));
            // Sem escritas a decorrer (cofre fechado, base já trocada): arrumar pastas vazias é seguro.
            return store.SweepOrphans(referenced, tidyEmptyShards: true).RemovedOrphans.Count;
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }

    private async Task MarkPartialAsync(RestorePlan plan, CancellationToken cancellationToken)
    {
        var repository = new SqliteVaultRepository(StagedDatabase);
        var store = new VaultPrivateMetadataStore(repository, _service.Crypto);
        var access = _stagedAccess ?? throw new InvalidOperationException("A sessão preparada já não existe.");

        // Uma só cópia, zerada: cópias soltas a atravessar `await` sobreviveriam à revogação.
        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var current = await store.ReadAsync(access.Header, vaultKey, cancellationToken).ConfigureAwait(false);
            var health = new VaultRestoreHealth(BackupId, DateTimeOffset.UtcNow,
                [.. plan.Missing.Select(missing => new MissingDocument(missing.DocumentId, missing.ContentId, missing.FileName, missing.SizeBytes))]);

            // Escrita na base preparada, antes da troca (último passo irreversível).
            await store.WriteAsync(access.Header, vaultKey, current with { RestoreHealth = health }, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    private int PromoteDocuments(RestorePlan plan)
    {
        var referenced = _documents.Select(document => document.ContentId).ToHashSet();
        var promoted = 0;

        foreach (var contentId in _stagedContentIds)
        {
            // Um documento não referenciado pela base restaurada não é promovido (evita ressuscitar apagados).
            if (!referenced.Contains(contentId)) continue;

            var staged = VaultRestoreService.ContentPath(Path.Combine(_staging, "documents"), contentId);
            var target = VaultRestoreService.ContentPath(_service.ContentRoot, contentId);
            if (!File.Exists(staged)) continue;

            if (File.Exists(target))
            {
                // Um `contentId` é um conteúdo para sempre: bytes diferentes quebram a garantia e nunca se sobrepõe o existente.
                if (!SameBytes(staged, target))
                    throw new RestoreRefusedException($"O conteúdo {contentId:N} já existe neste dispositivo com bytes diferentes.");
                File.Delete(staged);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(staged, target);
            promoted++;
        }
        return promoted;
    }

    private string? SwapDatabase()
    {
        string? preserved = null;
        if (File.Exists(_service.DatabasePath))
        {
            Directory.CreateDirectory(_service.BackupDirectory);
            var name = $"{SqliteBackupService.PreRestorePrefix}{Guid.NewGuid():N}.pvbak";
            var destination = Path.Combine(_service.BackupDirectory, name);
            var temporary = destination + ".tmp";
            try
            {
                SqliteBackupService.CreateConsistentSnapshot(_service.DatabasePath, temporary);
                using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                    stream.Flush(flushToDisk: true);
                File.Move(temporary, destination, overwrite: false);
                preserved = name;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        SqliteConnection.ClearAllPools();
        File.Move(StagedDatabase, _service.DatabasePath, overwrite: true);
        return preserved;
    }

    private static bool SameBytes(string first, string second)
    {
        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        if (a.Length != b.Length) return false;
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(a), SHA256.HashData(b));
    }

    private void TryDeleteStaging()
    {
        try { if (Directory.Exists(_staging)) Directory.Delete(_staging, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
