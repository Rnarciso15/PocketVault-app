// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.Core.Backups;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Backups;

/// <summary>
/// O adaptador do botão «Criar backup»: escreve o <c>.pvbak-full</c> e depois aplica a retenção
/// aos backups completos.
/// </summary>
/// <remarks>
/// A retenção segue a política dos rápidos (<c>SqliteBackupService.SelectRetained</c>) e só toca em
/// <c>.pvbak-full</c> com validação estrutural válida; os restantes ficam e não ocupam vaga. Falhar
/// a arrumação nunca falha o backup.
/// </remarks>
public sealed class FullBackupWriter : IFullBackupWriter
{
    private readonly FullBackupService _service;
    private readonly string _backupDirectory;

    public FullBackupWriter(FullBackupService service, string backupDirectory)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        _backupDirectory = Path.GetFullPath(backupDirectory);
    }

    public Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default) =>
        _service.EstimateAsync(cancellationToken);

    public async Task<FullBackupSummary> CreateAsync(VaultAccess access, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        var result = await _service.CreateAsync(access, progress, cancellationToken).ConfigureAwait(false);
        await PruneAsync().ConfigureAwait(false);
        return new FullBackupSummary(result.Descriptor, result.DocumentsIncluded, result.MissingAtBackupTime.Count);
    }

    public async Task<FullBackupSummary> CreateExternalAsync(VaultAccess access, string destinationDirectory,
        IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        var result = await _service.CreateExternalAsync(access, destinationDirectory, progress, cancellationToken).ConfigureAwait(false);
        return new FullBackupSummary(result.Descriptor, result.DocumentsIncluded, result.MissingAtBackupTime.Count);
    }

    private async Task PruneAsync()
    {
        try
        {
            if (!Directory.Exists(_backupDirectory)) return;
            var valid = new List<FileInfo>();
            foreach (var path in Directory.EnumerateFiles(_backupDirectory, "*" + BackupDescriptor.FullExtension, SearchOption.TopDirectoryOnly))
                if (await FullBackupService.HasIntactStructureAsync(path, CancellationToken.None).ConfigureAwait(false))
                    valid.Add(new FileInfo(path));

            var ordered = valid.OrderByDescending(file => file.CreationTimeUtc).ToArray();
            var retained = SqliteBackupService.SelectRetained(ordered);
            foreach (var file in ordered.Where(file => !retained.Contains(file.FullName))) File.Delete(file.FullName);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
