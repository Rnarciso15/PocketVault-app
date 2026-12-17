// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Core.Recovery;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;
using PocketVault.Application.Backups;

namespace PocketVault.Infrastructure.Backups;

/// <summary>
/// Restaurar por preparação: escrever tudo ao lado, validar, e só depois promover.
/// </summary>
/// <remarks>
/// <para>Os documentos não são extraídos diretamente para o acervo vivo (escreveria bytes por validar
/// e dependeria de um varrimento); prepara-se primeiro.</para>
///
/// <para><b>A preparação fica no mesmo volume</b>, em `data/.restore-&lt;backupId&gt;/`, para promover
/// ser um <c>rename</c> e não uma segunda cópia.</para>
///
/// <para><b>A base de dados é trocada em último lugar</b>; depois só resta apagar a preparação
/// (idempotente, retomável no arranque seguinte), pelo que não há rollback a fazer.</para>
///
/// <para>Os dois formatos passam por aqui: um `.pvbak` rápido é um `.pvbak-full` sem documentos.</para>
/// </remarks>
public sealed class VaultRestoreService
{
    private static readonly byte[] SqliteMagic = "SQLite format 3\0"u8.ToArray();
    private static readonly byte[] FullMagic = "PVBAKFULL\0"u8.ToArray();

    private readonly string _databasePath;
    private readonly string _contentRoot;
    private readonly string _backupDirectory;
    private readonly IKeyDerivationService _keyDerivation;
    private readonly ICryptoService _crypto;
    private readonly Func<string, long> _availableFreeSpace;
    private readonly IPostCommitBackupScheduler? _postCommitBackup;

    public VaultRestoreService(string databasePath, string contentRoot, string backupDirectory,
        IKeyDerivationService keyDerivation, ICryptoService crypto, Func<string, long>? availableFreeSpace = null,
        IPostCommitBackupScheduler? postCommitBackup = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        _databasePath = Path.GetFullPath(databasePath);
        _contentRoot = Path.GetFullPath(contentRoot);
        _backupDirectory = Path.GetFullPath(backupDirectory);
        _keyDerivation = keyDerivation ?? throw new ArgumentNullException(nameof(keyDerivation));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _availableFreeSpace = availableFreeSpace ?? DefaultFreeSpace;
        _postCommitBackup = postCommitBackup;
    }

    internal Task ScheduleBackupAfterRestoreAsync() => _postCommitBackup?.ScheduleAsync() ?? Task.CompletedTask;

    /// <summary>
    /// Prepara e valida. Não promove nada, e nada do que faz é visível para o cofre em uso.
    /// </summary>
    /// <remarks>Devolve uma sessão; descartá-la sem completar apaga a preparação e deixa tudo como estava.</remarks>
    public Task<VaultRestoreSession> PrepareAsync(string backupPath, ReadOnlyMemory<byte> masterPassword,
        VaultAccess? liveSession = null, IProgress<RestoreProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        PrepareInternalAsync(backupPath, masterPassword, liveSession, null, default, progress, cancellationToken);

    public Task<VaultRestoreSession> PrepareExternalAsync(string backupPath, ReadOnlyMemory<byte> masterPassword,
        IProgress<RestoreProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        if (!Path.IsPathFullyQualified(backupPath))
            throw new ArgumentException("O caminho do backup externo tem de ser completo.", nameof(backupPath));
        return PrepareInternalAsync(backupPath, masterPassword, null, null, default, progress, cancellationToken);
    }

    internal Task<VaultRestoreSession> PrepareForRecoveryValidationAsync(string backupPath, RecoveryKitState expected,
        ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken) =>
        PrepareInternalAsync(backupPath, default, null, expected, vaultKey, null, cancellationToken);

    internal Task<VaultRestoreSession> PrepareForExternalRecoveryValidationAsync(string backupPath, RecoveryKitState expected,
        ReadOnlyMemory<byte> vaultKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        if (!Path.IsPathFullyQualified(backupPath))
            throw new ArgumentException("O caminho do backup externo tem de ser completo.", nameof(backupPath));
        return PrepareInternalAsync(backupPath, default, null, expected, vaultKey, null, cancellationToken);
    }

    private async Task<VaultRestoreSession> PrepareInternalAsync(string backupPath, ReadOnlyMemory<byte> masterPassword,
        VaultAccess? liveSession, RecoveryKitState? recoveryState, ReadOnlyMemory<byte> recoveryVaultKey,
        IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        if (recoveryState is null && masterPassword.IsEmpty) throw new ArgumentException("A master password is required.", nameof(masterPassword));
        if (recoveryState is not null && recoveryVaultKey.Length != CryptoSizes.KeySize)
            throw new ArgumentException("A recovery vault key has an invalid length.", nameof(recoveryVaultKey));
        var source = Path.GetFullPath(backupPath);
        if (!File.Exists(source)) throw new FileNotFoundException("The selected backup does not exist.", source);

        var kind = await SniffAsync(source, cancellationToken).ConfigureAwait(false);
        FullBackupManifest? manifest = null;
        PvBakFullHeader? header = null;
        long required;
        Guid backupId;

        if (kind == BackupKind.Full)
        {
            var probe = OpenRead(source);
            await using (probe.ConfigureAwait(false))
            {
                header = await PvBakFullFormat.ReadHeaderAsync(probe, cancellationToken).ConfigureAwait(false);
                if (header.Version == PvBakFullFormat.FormatVersion)
                {
                    probe.Position = 0;
                    manifest = await PvBakFullFormat.ReadManifestAsync(probe, cancellationToken).ConfigureAwait(false);
                    if (manifest.VaultId == Guid.Empty) throw new FullBackupFormatException("O manifesto não identifica um cofre.");
                    required = manifest.Members.Sum(member => member.Bytes);
                    backupId = manifest.BackupId;
                }
                else
                {
                    required = new FileInfo(source).Length;
                    if (required > FullBackupLimits.MaximumTotalBytes)
                        throw new FullBackupFormatException("O backup excede o tamanho máximo do contentor.");
                    backupId = header.BackupId;
                }
            }
        }
        else
        {
            required = new FileInfo(source).Length;
            if (required > FullBackupLimits.MaximumDatabaseBytes)
                throw new FullBackupFormatException("O backup declara um tamanho impossível para uma base de dados.");
            backupId = Guid.NewGuid();
        }

        var dataDirectory = Path.GetDirectoryName(_databasePath) ?? throw new InvalidOperationException("The vault database path is invalid.");
        Directory.CreateDirectory(dataDirectory);
        RequireSameVolume(dataDirectory, _contentRoot);

        // Antes do primeiro byte: um restauro que enche o disco a meio deixa o utilizador sem espaço e sem restauro.
        var free = _availableFreeSpace(dataDirectory);
        if (free < required + FullBackupLimits.FreeSpaceHeadroomBytes)
            throw new RestoreRefusedException(
                $"Não há espaço suficiente: o restauro precisa de {required + FullBackupLimits.FreeSpaceHeadroomBytes} bytes e há {free} disponíveis.");

        var staging = Path.Combine(dataDirectory, $".restore-{backupId:N}");
        var session = new VaultRestoreSession(this, staging, backupId, manifest, liveSession, source, header);
        try
        {
            await session.StageAsync(source, kind, required, progress, cancellationToken).ConfigureAwait(false);
            await session.ValidateAsync(masterPassword, recoveryState, recoveryVaultKey, progress, cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal string DatabasePath => _databasePath;
    internal string ContentRoot => _contentRoot;
    internal string BackupDirectory => _backupDirectory;
    internal IKeyDerivationService KeyDerivation => _keyDerivation;
    internal ICryptoService Crypto => _crypto;

    internal static string ContentPath(string root, Guid contentId)
    {
        var name = contentId.ToString("N");
        return Path.Combine(root, name[..2], name + ".pvdoc");
    }

    private static long DefaultFreeSpace(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        return string.IsNullOrEmpty(root) ? long.MaxValue : new DriveInfo(root).AvailableFreeSpace;
    }

    private static void RequireSameVolume(string first, string second)
    {
        var a = Path.GetPathRoot(Path.GetFullPath(first));
        var b = Path.GetPathRoot(Path.GetFullPath(second));
        if (!string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A preparação e o destino têm de estar no mesmo volume: a promoção é um rename.");
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task<BackupKind> SniffAsync(string path, CancellationToken cancellationToken)
    {
        var probe = new byte[16];
        var stream = OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            var read = await stream.ReadAsync(probe, cancellationToken).ConfigureAwait(false);
            if (read >= FullMagic.Length && probe.AsSpan(0, FullMagic.Length).SequenceEqual(FullMagic)) return BackupKind.Full;
            if (read == probe.Length && probe.AsSpan().SequenceEqual(SqliteMagic)) return BackupKind.Quick;
            throw new FullBackupFormatException("O ficheiro não é um backup do PocketVault.");
        }
    }

    internal enum BackupKind { Quick, Full }
}
