// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Backups;

public sealed partial class VaultRestoreSession
{
    private static async Task<byte[]> CopyToAsync(Stream source, string target, long length, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
        await using (output.ConfigureAwait(false))
        {
            var hash = await PvBakFullFormat.CopyMemberAsync(source, output, length, progress, cancellationToken).ConfigureAwait(false);
            output.Flush(flushToDisk: true);
            return hash;
        }
    }

    private long _totalBytes;

    private IProgress<long>? Staging(IProgress<RestoreProgress>? inner, long completed, string? name, int documentsDone, int documentsTotal) =>
        inner is null ? null : new Relay(value => inner.Report(
            new RestoreProgress(RestorePhase.Staging, completed + value, _totalBytes, documentsDone, documentsTotal, name)));

    private sealed class Verifying(IProgress<RestoreProgress>? inner, long completed, long total, int done, int documents, string name)
        : IProgress<long>
    {
        public void Report(long value) =>
            inner?.Report(new RestoreProgress(RestorePhase.Verifying, completed + value, total, done, documents, name));
    }

    private sealed class Relay(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private async Task LoadV2ManifestAndStageDocumentsAsync(IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        var header = _backupHeader ?? throw new FullBackupFormatException("O cabeçalho v2 não está disponível.");
        var access = _stagedAccess ?? throw new InvalidOperationException("A base de dados ainda não foi aberta.");
        var databaseHash = _stagedDatabaseHash ?? throw new FullBackupFormatException("A base de dados preparada não tem resumo.");
        var input = new FileStream(_source, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (input.ConfigureAwait(false))
        {
            var currentHeader = await PvBakFullFormat.ReadHeaderAsync(input, cancellationToken).ConfigureAwait(false);
            if (currentHeader != header)
                throw new FullBackupFormatException("O cabeçalho mudou durante a validação.");
            input.Position += header.DatabaseBytes;

            var vaultKey = access.VaultKey.ToArray();
            try
            {
                var context = new EnvelopeContext(EnvelopePurpose.BackupMetadata, access.Header.VaultKeyId,
                    access.Header.SchemaVersion, header.BackupId, access.Header.VaultId);
                _manifest = await PvBakFullFormat.ReadManifestV2Async(input, header, _service.Crypto, context, vaultKey, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally { CryptographicOperations.ZeroMemory(vaultKey); }

            if (!CryptographicOperations.FixedTimeEquals(databaseHash, _manifest.Database.Sha256))
                throw new BackupIntegrityException("base de dados", 0, new InvalidDataException());

            var documents = _manifest.Documents.ToArray();
            var done = header.DatabaseBytes;
            for (var index = 0; index < documents.Length; index++)
            {
                var member = documents[index];
                _liveSession?.ThrowIfRevoked();
                cancellationToken.ThrowIfCancellationRequested();
                var length = await PvBakFullFormat.ReadMemberLengthAsync(input, FullBackupMemberKind.Document, cancellationToken)
                    .ConfigureAwait(false);
                if (length != member.Bytes)
                    throw new FullBackupFormatException("Um documento não tem o tamanho declarado no manifesto autenticado.");

                var target = VaultRestoreService.ContentPath(StagedDocuments, member.ContentId);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024,
                    FileOptions.Asynchronous);
                byte[] hash;
                await using (output.ConfigureAwait(false))
                {
                    hash = await PvBakFullFormat.CopyMemberAsync(input, output, length,
                        Staging(progress, done, member.Name, index, documents.Length), cancellationToken).ConfigureAwait(false);
                    output.Flush(flushToDisk: true);
                }
                if (!CryptographicOperations.FixedTimeEquals(hash, member.Sha256))
                    throw new BackupIntegrityException("documento", index, new InvalidDataException());

                _stagedContentIds.Add(member.ContentId);
                done += length;
            }

            if (input.Position != input.Length)
                throw new FullBackupFormatException("O backup tem bytes a mais no fim.");
        }
    }
}
