// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Application.Backups;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Backups;

/// <summary>O que o backup completo levou, e o que não encontrou para levar.</summary>
public sealed record FullBackupResult(
    BackupDescriptor Descriptor,
    Guid BackupId,
    int DocumentsIncluded,
    IReadOnlyList<MissingDocument> MissingAtBackupTime)
{
    public bool WasComplete => MissingAtBackupTime.Count == 0;
}

/// <summary>
/// O `.pvbak-full`: a base de dados e os documentos, num ficheiro só.
/// </summary>
/// <remarks>
/// <para><b>A ordem decide se o backup nasce coerente:</b> o retrato da base de dados é tirado primeiro
/// e a lista de documentos sai dele. Ao contrário, um documento importado no intervalo ficaria
/// referenciado sem ser levado; nesta ordem sobra no máximo um membro a mais, que o restauro não
/// promove (<b>o erro possível é o inofensivo</b>).</para>
///
/// <para><b>Um cofre já incompleto continua a poder ser salvaguardado:</b> o backup leva o que existe e
/// diz o que faltava.</para>
/// </remarks>
public sealed class FullBackupService
{
    private readonly string _databasePath;
    private readonly string _contentRoot;
    private readonly string _backupDirectory;
    private readonly ICryptoService _crypto;
    private readonly Func<string, long> _availableFreeSpace;

    public const string Extension = BackupDescriptor.FullExtension;

    public FullBackupService(string databasePath, string contentRoot, string backupDirectory, ICryptoService crypto,
        Func<string, long>? availableFreeSpace = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        _databasePath = Path.GetFullPath(databasePath);
        _contentRoot = Path.GetFullPath(contentRoot);
        _backupDirectory = Path.GetFullPath(backupDirectory);
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _availableFreeSpace = availableFreeSpace ?? DefaultFreeSpace;
    }

    /// <summary>
    /// Quanto um backup completo ocupa agora, sem chaves: o tamanho da base de dados mais o dos
    /// ficheiros <c>.pvdoc</c>. Inclui ficheiros que o cofre já não referencia (ainda por varrer),
    /// o que torna a estimativa, no pior caso, um pouco generosa.
    /// </summary>
    public Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var database = File.Exists(_databasePath) ? new FileInfo(_databasePath).Length : 0;
            long documentBytes = 0;
            var files = 0;
            if (Directory.Exists(_contentRoot))
            {
                foreach (var path in Directory.EnumerateFiles(_contentRoot, "*.pvdoc", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try { documentBytes += new FileInfo(path).Length; files++; }
                    catch (FileNotFoundException) { }
                }
            }
            return new FullBackupEstimate(database, documentBytes, files);
        }, cancellationToken);

    public Task<FullBackupResult> CreateAsync(VaultAccess access, IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        CreateCoreAsync(access, _backupDirectory, false, null, progress, cancellationToken);

    public async Task<FullBackupResult> CreateExternalAsync(VaultAccess access, string destinationDirectory,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var directory = Path.GetFullPath(destinationDirectory);
            return await access.CommitAsync(async () =>
            {
                var result = await CreateCoreAsync(access, directory, true, vaultKey, progress, cancellationToken).ConfigureAwait(false);
                await PruneExternalAsync(directory, Path.Combine(directory, result.Descriptor.FileName), access, cancellationToken).ConfigureAwait(false);
                return result;
            }).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    private async Task<FullBackupResult> CreateCoreAsync(VaultAccess access, string destinationDirectory, bool encryptedManifest,
        byte[]? vaultKey, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        access.ThrowIfRevoked();
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_databasePath)) throw new FileNotFoundException("The vault database does not exist.");

        Directory.CreateDirectory(_backupDirectory);
        if (encryptedManifest)
        {
            if (!Directory.Exists(destinationDirectory))
                throw new DirectoryNotFoundException("O destino externo do backup não está disponível.");
        }
        else Directory.CreateDirectory(destinationDirectory);
        var backupId = Guid.NewGuid();
        var name = $"backup-{backupId:N}{Extension}";
        var destination = Path.Combine(destinationDirectory, name);
        var temporary = Path.Combine(destinationDirectory, $".{name}.tmp");
        var snapshot = Path.Combine(_backupDirectory, $".{name}.db.tmp");

        try
        {
            // O retrato primeiro; a lista de documentos sai dele e não da pasta.
            await Task.Run(() => SqliteBackupService.CreateConsistentSnapshot(_databasePath, snapshot), cancellationToken).ConfigureAwait(false);
            FlushFile(snapshot);

            var documents = await ReadDocumentsFromSnapshotAsync(snapshot, access, cancellationToken).ConfigureAwait(false);

            var members = new List<FullBackupMember>
            {
                new(FullBackupMemberKind.Database, "vault.db", new FileInfo(snapshot).Length, new byte[32])
            };
            var missing = new List<MissingDocument>();
            var sources = new List<string>();

            foreach (var document in documents.OrderBy(document => document.ContentId))
            {
                var path = ContentPath(document.ContentId);
                if (!File.Exists(path))
                {
                    missing.Add(new MissingDocument(document.DocumentId, document.ContentId, document.FileName, document.SizeBytes));
                    continue;
                }
                members.Add(new FullBackupMember(FullBackupMemberKind.Document,
                    PvBakFullFormat.DocumentMemberName(document.ContentId), new FileInfo(path).Length, new byte[32],
                    document.DocumentId, document.ContentId));
                sources.Add(path);
            }

            var manifest = new FullBackupManifest(encryptedManifest ? PvBakFullFormat.EncryptedManifestFormatVersion : PvBakFullFormat.FormatVersion, backupId, access.Header.VaultId,
                DateTimeOffset.UtcNow, access.Header.SchemaVersion, members);

            // Recusar antes do primeiro byte é gratuito; descobrir a falta de espaço a meio não.
            var required = members.Sum(member => member.Bytes) + FullBackupLimits.FreeSpaceHeadroomBytes;
            var free = _availableFreeSpace(destinationDirectory);
            if (free < required) throw new InsufficientBackupSpaceException(required, free);

            await WriteContainerAsync(temporary, snapshot, sources, manifest, access, vaultKey, progress, cancellationToken).ConfigureAwait(false);
            access.ThrowIfRevoked();
            _ = await VerifyAsync(temporary, access, cancellationToken).ConfigureAwait(false);

            access.ThrowIfRevoked();
            cancellationToken.ThrowIfCancellationRequested();
            var verifiedLength = new FileInfo(temporary).Length;
            File.Move(temporary, destination, overwrite: false);
            var file = new FileInfo(destination);
            if (file.Length != verifiedLength)
            {
                TryDelete(destination);
                throw new FullBackupFormatException("O ficheiro promovido não preservou o tamanho verificado.");
            }
            return new FullBackupResult(new BackupDescriptor(file.Name, file.CreationTimeUtc, file.Length),
                backupId, sources.Count, missing);
        }
        finally
        {
            TryDelete(temporary);
            TryDelete(snapshot);
        }
    }

    private async Task WriteContainerAsync(string temporary, string snapshot, IReadOnlyList<string> documentPaths,
        FullBackupManifest manifest, VaultAccess access, byte[]? vaultKey, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
        await using (output.ConfigureAwait(false))
        {
            var hashes = new byte[manifest.Members.Count][];
            long written = 0;
            var relay = new Relay(progress, () => written);

            long manifestStart;
            long manifestLength = 0;
            if (manifest.FormatVersion == PvBakFullFormat.EncryptedManifestFormatVersion)
            {
                var key = vaultKey ?? throw new InvalidOperationException("O writer externo precisa da VEK.");
                await PvBakFullFormat.WriteHeaderV2Async(output, manifest, cancellationToken).ConfigureAwait(false);
                var databaseStream = new FileStream(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                await using (databaseStream.ConfigureAwait(false))
                    hashes[0] = await PvBakFullFormat.CopyMemberAsync(databaseStream, output, manifest.Members[0].Bytes,
                        relay, cancellationToken).ConfigureAwait(false);
                written += manifest.Members[0].Bytes;
                manifestStart = output.Position;
                var context = new EnvelopeContext(EnvelopePurpose.BackupMetadata, access.Header.VaultKeyId,
                    access.Header.SchemaVersion, manifest.BackupId, access.Header.VaultId);
                await PvBakFullFormat.WriteManifestV2Async(output, manifest, _crypto, context, key, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                manifestStart = await PvBakFullFormat.WriteManifestAsync(output, manifest, cancellationToken).ConfigureAwait(false);
                manifestLength = output.Position - manifestStart;
                var databaseStream = new FileStream(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                await using (databaseStream.ConfigureAwait(false))
                    hashes[0] = await PvBakFullFormat.WriteMemberAsync(output, databaseStream, manifest.Members[0].Bytes,
                        relay, cancellationToken).ConfigureAwait(false);
                written += manifest.Members[0].Bytes;
            }

            for (var index = 0; index < documentPaths.Count; index++)
            {
                var member = manifest.Members[index + 1];
                var content = new FileStream(documentPaths[index], FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                await using (content.ConfigureAwait(false))
                    hashes[index + 1] = await PvBakFullFormat.WriteMemberAsync(output, content, member.Bytes, relay, cancellationToken).ConfigureAwait(false);
                written += member.Bytes;
            }

            var completed = manifest with
            {
                Members = [.. manifest.Members.Select((member, index) => member with { Sha256 = hashes[index] })]
            };
            access.ThrowIfRevoked();
            if (manifest.FormatVersion == PvBakFullFormat.EncryptedManifestFormatVersion)
            {
                var context = new EnvelopeContext(EnvelopePurpose.BackupMetadata, access.Header.VaultKeyId,
                    access.Header.SchemaVersion, manifest.BackupId, access.Header.VaultId);
                await PvBakFullFormat.RewriteManifestV2Async(output, manifestStart, completed, _crypto, context,
                    vaultKey!, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await PvBakFullFormat.RewriteManifestAsync(output, manifestStart, completed, manifestLength, cancellationToken).ConfigureAwait(false);
            }
            output.Flush(flushToDisk: true);
        }
    }

    /// <summary>
    /// Relê o que acabou de escrever e confere todos os resumos.
    /// </summary>
    /// <remarks>Uma passagem de leitura a mais: um backup só é usado quando já não há alternativa.</remarks>
    private async Task<FullBackupManifest> VerifyAsync(string path, VaultAccess access, CancellationToken cancellationToken)
    {
        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (input.ConfigureAwait(false))
        {
            var header = await PvBakFullFormat.ReadHeaderAsync(input, cancellationToken).ConfigureAwait(false);
            var firstDocument = 0;
            FullBackupManifest manifest;
            if (header.Version == PvBakFullFormat.EncryptedManifestFormatVersion)
            {
                var databaseHash = await PvBakFullFormat.CopyMemberAsync(input, Stream.Null, header.DatabaseBytes, null, cancellationToken).ConfigureAwait(false);
                var vaultKey = access.VaultKey.ToArray();
                try
                {
                    var context = new EnvelopeContext(EnvelopePurpose.BackupMetadata, access.Header.VaultKeyId,
                        access.Header.SchemaVersion, header.BackupId, access.Header.VaultId);
                    manifest = await PvBakFullFormat.ReadManifestV2Async(input, header, _crypto, context, vaultKey, cancellationToken).ConfigureAwait(false);
                }
                finally { CryptographicOperations.ZeroMemory(vaultKey); }
                if (!databaseHash.AsSpan().SequenceEqual(manifest.Database.Sha256))
                    throw new FullBackupFormatException("A base de dados não corresponde ao resumo autenticado.");
                firstDocument = 1;
            }
            else
            {
                input.Position = 0;
                manifest = await PvBakFullFormat.ReadManifestAsync(input, cancellationToken).ConfigureAwait(false);
            }

            for (var index = firstDocument; index < manifest.Members.Count; index++)
            {
                var member = manifest.Members[index];
                var length = await PvBakFullFormat.ReadMemberLengthAsync(input, member.Kind, cancellationToken).ConfigureAwait(false);
                if (length != member.Bytes) throw new FullBackupFormatException("Um membro não tem o tamanho que o manifesto declara.");
                var hash = await PvBakFullFormat.CopyMemberAsync(input, Stream.Null, length, null, cancellationToken).ConfigureAwait(false);
                if (!hash.AsSpan().SequenceEqual(member.Sha256))
                    throw new FullBackupFormatException("Um membro não corresponde ao resumo escrito.");
            }
            if (input.Position != input.Length) throw new FullBackupFormatException("O backup tem bytes a mais no fim.");
            return manifest;
        }
    }

    internal async Task PruneExternalAsync(string destinationDirectory, string promotedFile, VaultAccess access,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!Directory.Exists(destinationDirectory)) return;
            var verified = new List<(string Path, DateTimeOffset CreatedUtc)>();
            foreach (var path in Directory.EnumerateFiles(destinationDirectory, "*" + Extension, SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                        4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    var header = await PvBakFullFormat.ReadHeaderAsync(input, cancellationToken).ConfigureAwait(false);
                    if (header.Version != PvBakFullFormat.EncryptedManifestFormatVersion) continue;
                    var manifest = await VerifyAsync(path, access, cancellationToken).ConfigureAwait(false);
                    if (manifest.VaultId == access.Header.VaultId)
                        verified.Add((Path.GetFullPath(path), manifest.CreatedUtc));
                }
                catch (Exception exception) when (exception is FullBackupFormatException or IOException or UnauthorizedAccessException
                    or System.Text.Json.JsonException or FormatException or ArgumentException or InvalidDataException or CryptographicException)
                {
                    // Uma cópia que não pode ser autenticada fica no destino e não ganha vaga de retenção.
                }
            }

            var promoted = Path.GetFullPath(promotedFile);
            if (!verified.Any(item => string.Equals(item.Path, promoted, StringComparison.OrdinalIgnoreCase))) return;
            var ordered = verified.OrderByDescending(item => item.CreatedUtc)
                .ThenByDescending(item => item.Path, StringComparer.OrdinalIgnoreCase).ToArray();
            var retained = ordered.Take(5).Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!retained.Contains(promoted))
            {
                retained.Remove(ordered[4].Path);
                retained.Add(promoted);
            }
            foreach (var item in verified)
            {
                if (retained.Contains(item.Path) || string.Equals(item.Path, promoted, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(item.Path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException) { }
    }

    private static async Task<IReadOnlyList<DocumentMetadata>> ReadDocumentsFromSnapshotAsync(string snapshot, VaultAccess access, CancellationToken cancellationToken)
    {
        if (access.Header.SchemaVersion < VaultHeaderContextCodec.DocumentsSchemaVersion) return [];
        var repository = new SqliteVaultRepository(snapshot);
        var store = new DocumentContentStore(Path.Combine(Path.GetDirectoryName(snapshot)!, ".no-content"), new Cryptography.AesGcmCryptoService());
        var documents = new VaultDocumentService(repository, store, new Cryptography.AesGcmCryptoService(), new Documents.FileDocumentExportWriter());
        return await documents.ReadAllAsync(access, cancellationToken).ConfigureAwait(false);
    }

    private string ContentPath(Guid contentId)
    {
        var name = contentId.ToString("N");
        return Path.Combine(_contentRoot, name[..2], name + ".pvdoc");
    }

    private static long DefaultFreeSpace(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        return string.IsNullOrEmpty(root) ? long.MaxValue : new DriveInfo(root).AvailableFreeSpace;
    }

    /// <summary>
    /// A estrutura de um <c>.pvbak-full</c>, sem o ler todo: magia, manifesto e o comprimento de
    /// cada membro contra o do ficheiro. É a validação barata da retenção; os resumos só se
    /// conferem na criação e no restauro.
    /// </summary>
    internal static async Task<bool> HasIntactStructureAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            await using (input.ConfigureAwait(false))
            {
                var manifest = await PvBakFullFormat.ReadManifestAsync(input, cancellationToken).ConfigureAwait(false);
                foreach (var member in manifest.Members)
                {
                    var length = await PvBakFullFormat.ReadMemberLengthAsync(input, member.Kind, cancellationToken).ConfigureAwait(false);
                    if (length != member.Bytes || input.Position + length > input.Length) return false;
                    input.Seek(length, SeekOrigin.Current);
                }
                return input.Position == input.Length;
            }
        }
        catch (Exception exception) when (exception is FullBackupFormatException or IOException or UnauthorizedAccessException
            or System.Text.Json.JsonException or FormatException or ArgumentException or InvalidDataException)
        {
            return false;
        }
    }

    private static void FlushFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        stream.Flush(flushToDisk: true);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Soma o progresso dos membros já escritos ao do membro em curso.</summary>
    private sealed class Relay(IProgress<long>? inner, Func<long> completed) : IProgress<long>
    {
        public void Report(long value) => inner?.Report(completed() + value);
    }
}
