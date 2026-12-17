// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Backups;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Backups;

/// <summary>
/// Quanto um backup completo ocupa agora: a base de dados mais os ficheiros dos documentos.
/// Calcula-se sem chaves, a partir dos tamanhos em disco, e serve para avisar e para o progresso.
/// </summary>
public sealed record FullBackupEstimate(long DatabaseBytes, long DocumentBytes, int DocumentFiles)
{
    public long TotalBytes => DatabaseBytes + DocumentBytes;
}

/// <summary>O que o backup completo levou. Só contagens: nomes de documentos são metadados cifrados.</summary>
public sealed record FullBackupSummary(BackupDescriptor Descriptor, int DocumentsIncluded, int DocumentsMissing);

/// <summary>O adaptador que escreve o <c>.pvbak-full</c> a partir de uma sessão já autorizada.</summary>
public interface IFullBackupWriter
{
    Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default);

    /// <param name="progress">Bytes escritos até agora, contando a base de dados e os documentos.</param>
    Task<FullBackupSummary> CreateAsync(VaultAccess access, IProgress<long>? progress, CancellationToken cancellationToken = default);

    /// <summary>Escreve v2 apenas para um diretório escolhido explicitamente pelo utilizador.</summary>
    Task<FullBackupSummary> CreateExternalAsync(VaultAccess access, string destinationDirectory,
        IProgress<long>? progress, CancellationToken cancellationToken = default);
}

/// <summary>
/// O botão «Criar backup» visto de cima: estimar, criar, relatar progresso, cancelar. Não conhece
/// sessões nem chaves; quem o implementa resolve a sessão viva.
/// </summary>
public interface IFullBackupCreation
{
    Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default);
    Task<FullBackupSummary> CreateAsync(IProgress<long>? progress, CancellationToken cancellationToken = default);
    Task<FullBackupSummary> CreateExternalAsync(string destinationDirectory, IProgress<long>? progress,
        CancellationToken cancellationToken = default);
}
