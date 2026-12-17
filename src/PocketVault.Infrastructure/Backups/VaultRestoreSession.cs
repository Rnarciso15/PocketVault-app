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
using PocketVault.Core.Recovery;

namespace PocketVault.Infrastructure.Backups;

/// <summary>
/// Um restauro preparado, à espera de resposta.
/// </summary>
/// <remarks>
/// <b>Nada é promovido antes de o utilizador responder</b>: preparar e completar são duas chamadas e,
/// entre elas, o cofre em uso está inteiro. Descartar sem completar é o «cancelar» e apaga a preparação.
///
/// Guarda a sessão aberta sobre a base de dados preparada (para escrever a marca de restauro
/// incompleto sem pedir a password outra vez); é zerada ao descartar, por qualquer caminho.
/// </remarks>
public sealed partial class VaultRestoreSession : IAsyncDisposable
{
    private readonly VaultRestoreService _service;
    private readonly string _staging;
    private readonly string _source;
    private FullBackupManifest? _manifest;
    private readonly VaultAccess? _liveSession;
    private readonly List<Guid> _stagedContentIds = [];
    private PvBakFullHeader? _backupHeader;
    private byte[]? _stagedDatabaseHash;

    private VaultAccess? _stagedAccess;
    private IReadOnlyList<DocumentMetadata> _documents = [];
    private RestorePlan? _plan;
    private bool _completed;

    internal VaultRestoreSession(VaultRestoreService service, string staging, Guid backupId,
        FullBackupManifest? manifest, VaultAccess? liveSession, string source, PvBakFullHeader? backupHeader)
    {
        _service = service;
        _staging = staging;
        _manifest = manifest;
        _liveSession = liveSession;
        _source = source;
        _backupHeader = backupHeader;
        BackupId = backupId;
    }

    public Guid BackupId { get; }

    public RestorePlan Plan => _plan ?? throw new InvalidOperationException("O restauro ainda não foi validado.");

    /// <summary>Se falta alguma coisa, isto diz se o cofre restaurado pode sequer ser marcado.</summary>
    /// <remarks>Sem bloco de metadados de segurança não há onde guardar a marca, e um restauro parcial sem marca é proibido: só resta cancelar ou usar o backup completo.</remarks>
    public bool CanRecordPartialRestore { get; private set; }

    private string StagedDatabase => Path.Combine(_staging, "vault.db");
    private string StagedDocuments => Path.Combine(_staging, "documents");

    internal async Task StageAsync(string source, VaultRestoreService.BackupKind kind, long totalBytes,
        IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_staging);
        Directory.CreateDirectory(StagedDocuments);
        _totalBytes = totalBytes;

        var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (input.ConfigureAwait(false))
        {
            if (kind == VaultRestoreService.BackupKind.Quick)
            {
                var length = new FileInfo(source).Length;
                _ = await CopyToAsync(input, StagedDatabase, length,
                    Staging(progress, 0, "vault.db", 0, 0), cancellationToken).ConfigureAwait(false);
                return;
            }

            var header = await PvBakFullFormat.ReadHeaderAsync(input, cancellationToken).ConfigureAwait(false);
            if (_backupHeader != header)
                throw new FullBackupFormatException("O cabeçalho mudou entre a leitura e a preparação.");
            if (header.Version == PvBakFullFormat.EncryptedManifestFormatVersion)
            {
                _stagedDatabaseHash = await CopyToAsync(input, StagedDatabase, header.DatabaseBytes,
                    Staging(progress, 0, "vault.db", 0, 0), cancellationToken).ConfigureAwait(false);
                return;
            }

            input.Position = 0;
            _ = await PvBakFullFormat.ReadManifestAsync(input, cancellationToken).ConfigureAwait(false);
            var documentsTotal = _manifest!.Members.Count(member => member.Kind == FullBackupMemberKind.Document);
            var documentsDone = 0;
            long done = 0;
            foreach (var member in _manifest!.Members)
            {
                _liveSession?.ThrowIfRevoked();
                cancellationToken.ThrowIfCancellationRequested();

                var length = await PvBakFullFormat.ReadMemberLengthAsync(input, member.Kind, cancellationToken).ConfigureAwait(false);
                if (length != member.Bytes)
                    throw new FullBackupFormatException($"O membro «{member.Name}» não tem o tamanho que o manifesto declara.");

                // O caminho sai do `contentId`, nunca do nome que vem no ficheiro.
                var target = member.Kind == FullBackupMemberKind.Database
                    ? StagedDatabase
                    : VaultRestoreService.ContentPath(StagedDocuments, member.ContentId);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                var relay = Staging(progress, done, member.Name, documentsDone, documentsTotal);
                var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
                byte[] hash;
                await using (output.ConfigureAwait(false))
                {
                    hash = await PvBakFullFormat.CopyMemberAsync(input, output, length, relay, cancellationToken).ConfigureAwait(false);
                    output.Flush(flushToDisk: true);
                }

                if (!CryptographicOperations.FixedTimeEquals(hash, member.Sha256))
                    throw new FullBackupFormatException($"O membro «{member.Name}» não corresponde ao resumo do manifesto.");

                if (member.Kind == FullBackupMemberKind.Document) { _stagedContentIds.Add(member.ContentId); documentsDone++; }
                done += length;
            }
        }
    }

    /// <summary>
    /// Valida tudo, incluindo cada bloco de cada documento referenciado.
    /// </summary>
    /// <remarks>
    /// A verificação profunda não tem interruptor: sem ela só se autentica o cabeçalho de cada documento,
    /// o que não apanha um ficheiro já corrompido antes do backup, e um restauro de desastre não tem
    /// segunda hipótese. O custo (uma passagem de leitura e decifra, cerca de um quinto da preparação)
    /// mostra-se no progresso em vez de baixar a fasquia.
    /// </remarks>
    internal async Task ValidateAsync(ReadOnlyMemory<byte> masterPassword, RecoveryKitState? recoveryState,
        ReadOnlyMemory<byte> recoveryVaultKey, IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        await RequireHealthyDatabaseAsync(StagedDatabase, cancellationToken).ConfigureAwait(false);

        var repository = new SqliteVaultRepository(StagedDatabase);
        var vault = new VaultService(repository, _service.KeyDerivation, _service.Crypto);

        if (recoveryState is null)
        {
            // A Master Password entra aqui, antes de qualquer promoção.
            _stagedAccess = await vault.OpenAsync(masterPassword, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var snapshot = await ((IRecoveryKitStore)repository).ReadAsync(cancellationToken).ConfigureAwait(false);
            if (!HeaderEquals(snapshot.Header, recoveryState.Header)
                || !NullableBytesEqual(SerializeKit(snapshot.Kit), SerializeKit(recoveryState.Kit))
                || !NullableBytesEqual(snapshot.SecurityBytes, recoveryState.SecurityBytes))
                throw new BackupIntegrityException("kit de recuperação", 0, new InvalidDataException());
            _stagedAccess = new VaultAccess(snapshot.Header, new PocketVault.Core.Cryptography.SensitiveBuffer(recoveryVaultKey.ToArray()));
        }
        var header = _stagedAccess.Header;

        // Um backup anterior ao kit apagaria o único caminho de recuperação de um cofre já migrado: recusa-se na preparação.
        if (File.Exists(_service.DatabasePath))
        {
            var active = new SqliteVaultRepository(_service.DatabasePath);
            var schemaCommand = new SqliteConnectionStringBuilder { DataSource = _service.DatabasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            await using var activeConnection = new SqliteConnection(schemaCommand);
            await activeConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using var currentSchemaCommand = activeConnection.CreateCommand();
            currentSchemaCommand.CommandText = "SELECT schema_version FROM vault_header WHERE singleton=1;";
            var activeSchemaValue = await currentSchemaCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (activeSchemaValue is long activeSchema && activeSchema >= VaultHeaderContextCodec.RecoveryKitSchemaVersion)
            {
                _ = await active.ReadHeaderAsync(cancellationToken).ConfigureAwait(false); // valida também o descriptor ativo
                if (header.SchemaVersion < VaultHeaderContextCodec.RecoveryKitSchemaVersion)
                    throw new RestoreRefusedException("Este backup é anterior ao kit de recuperação e não pode substituir o cofre ativo.");
            }
        }

        if (_backupHeader?.Version == PvBakFullFormat.EncryptedManifestFormatVersion)
            await LoadV2ManifestAndStageDocumentsAsync(progress, cancellationToken).ConfigureAwait(false);

        if (_manifest is not null && _manifest.VaultId != header.VaultId)
            throw new FullBackupFormatException("O manifesto diz respeito a outro cofre.");

        // Todos os registos cifrados são autenticados antes de qualquer promoção (ver StagedVaultIntegrity).
        _liveSession?.ThrowIfRevoked();
        await StagedVaultIntegrity.VerifyAsync(repository, vault, _stagedAccess, _service.Crypto, _service.KeyDerivation,
            progress is null ? null : records => progress.Report(new RestoreProgress(RestorePhase.Verifying, records, 0, 0, 0, null)),
            cancellationToken).ConfigureAwait(false);

        var stagedStore = new DocumentContentStore(StagedDocuments, _service.Crypto);
        var liveStore = new DocumentContentStore(_service.ContentRoot, _service.Crypto);
        var documents = new VaultDocumentService(repository, stagedStore, _service.Crypto, new Documents.FileDocumentExportWriter());

        // Leitura completa e autenticada: uma linha ilegível lança.
        try { _documents = await documents.ReadAllAsync(_stagedAccess, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (StagedVaultIntegrity.IsDamage(exception)) { throw new BackupIntegrityException("documento", 0, exception); }

        var missing = new List<MissingDocument>();
        var alreadyPresent = 0;
        var referenced = new HashSet<Guid>();
        var verifiedBytes = 0L;
        var verifiedDocuments = 0;
        var totalToVerify = _documents.Sum(document => document.SizeBytes);

        foreach (var document in _documents)
        {
            _liveSession?.ThrowIfRevoked();
            cancellationToken.ThrowIfCancellationRequested();
            referenced.Add(document.ContentId);
            var inStaging = stagedStore.Exists(document.ContentId);
            var inLive = liveStore.Exists(document.ContentId);
            if (!inStaging && !inLive)
            {
                missing.Add(new MissingDocument(document.DocumentId, document.ContentId, document.FileName, document.SizeBytes));
                continue;
            }

            // Autentica o cabeçalho e cruza-o com a linha; recusa-se agora, não quando for aberto.
            var store = inStaging ? stagedStore : liveStore;
            DocumentContentHeader contentHeader;
            try { contentHeader = await store.ReadHeaderAsync(_stagedAccess, document.DocumentId, document.ContentId, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (StagedVaultIntegrity.IsDamage(exception)) { throw new BackupIntegrityException("conteúdo de documento", verifiedDocuments, exception); }
            if (contentHeader.TotalChunks != document.TotalChunks
                || contentHeader.TotalPlaintextBytes != document.SizeBytes
                || !CryptographicOperations.FixedTimeEquals(contentHeader.PlaintextSha256, document.ContentSha256))
                throw new RestoreRefusedException($"O documento «{document.FileName}» não corresponde ao que o cofre regista sobre ele.");

            // Ler até ao fim autentica todos os blocos e confere o resumo do conteúdo.
            var atStart = verifiedBytes;
            var chunks = new Verifying(progress, atStart, totalToVerify, verifiedDocuments, _documents.Count, document.FileName);
            try { await store.ReadAsync(_stagedAccess, document.DocumentId, document.ContentId, Stream.Null, chunks, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (StagedVaultIntegrity.IsDamage(exception)) { throw new BackupIntegrityException("conteúdo de documento", verifiedDocuments, exception); }
            verifiedBytes = atStart + document.SizeBytes;
            verifiedDocuments++;

            if (!inStaging) alreadyPresent++;
        }

        CanRecordPartialRestore = missing.Count == 0
            || await repository.ReadSecurityMetadataAsync(header.VaultId, cancellationToken).ConfigureAwait(false) is not null;

        // Contado antes de apagar, para se poder perguntar antes do irreversível.
        var toReclaim = liveStore.ListContent().Keys.Count(contentId => !referenced.Contains(contentId));

        _plan = new RestorePlan(BackupId, header.VaultId, _documents.Count,
            _stagedContentIds.Count(referenced.Contains), alreadyPresent, toReclaim, missing,
            [.. _stagedContentIds.Where(contentId => !referenced.Contains(contentId))]);
    }

    private static bool HeaderEquals(VaultHeader left, VaultHeader right) => left.FormatVersion == right.FormatVersion
        && left.SchemaVersion == right.SchemaVersion && left.VaultId == right.VaultId && left.VaultKeyId == right.VaultKeyId
        && left.KdfAlgorithm == right.KdfAlgorithm && left.KdfParameters == right.KdfParameters
        && left.Salt.AsSpan().SequenceEqual(right.Salt) && left.WrappedVaultKey.AsSpan().SequenceEqual(right.WrappedVaultKey);

    private static byte[]? SerializeKit(RecoveryKitRecord? record) => record is null ? null : RecoveryKitCodec.Serialize(record);
    private static bool NullableBytesEqual(byte[]? left, byte[]? right) => left is null ? right is null
        : right is not null && left.AsSpan().SequenceEqual(right);

    /// <summary>
    /// Promove os documentos e troca a base de dados. Depois disto não há nada irreversível.
    /// </summary>
    /// <remarks>Faltando documentos, só passa com <paramref name="allowPartial"/> explícito; não há degradação automática.</remarks>
    public async Task<RestoreOutcome> CompleteAsync(bool allowPartial, CancellationToken cancellationToken = default)
    {
        if (_completed) throw new InvalidOperationException("Este restauro já foi concluído.");
        var plan = Plan;
        _liveSession?.ThrowIfRevoked();

        if (!plan.IsComplete)
        {
            if (!allowPartial)
                throw new RestoreRefusedException(
                    $"Faltam {plan.Missing.Count} documentos neste backup. O restauro completo não é possível.", plan.Missing);
            if (!CanRecordPartialRestore)
                throw new RestoreRefusedException(
                    "Este cofre não tem onde registar um restauro incompleto, e um restauro incompleto sem registo não é feito.", plan.Missing);

            await MarkPartialAsync(plan, cancellationToken).ConfigureAwait(false);
        }

        var promoted = PromoteDocuments(plan);

        _liveSession?.ThrowIfRevoked();
        cancellationToken.ThrowIfCancellationRequested();
        var preserved = SwapDatabase();

        // O conteúdo não referenciado perdeu o dono com a base antiga; faz-se aqui porque o varrimento por
        // sessão exige o esquema dos documentos, que um cofre restaurado pode não ter.
        var reclaimed = ReclaimUnreferencedContent();

        // A partir daqui só resta arrumar, e arrumar é idempotente.
        _completed = true;
        _stagedAccess?.Dispose();
        _stagedAccess = null;
        TryDeleteStaging();
        await _service.ScheduleBackupAfterRestoreAsync().ConfigureAwait(false);

        return new RestoreOutcome(BackupId, promoted, plan.DocumentsAlreadyPresent,
            plan.NotReferenced.Count, reclaimed, plan.Missing, preserved);
    }

    public ValueTask DisposeAsync()
    {
        _stagedAccess?.Dispose();
        _stagedAccess = null;
        SqliteConnection.ClearAllPools();
        TryDeleteStaging();
        return ValueTask.CompletedTask;
    }
}
