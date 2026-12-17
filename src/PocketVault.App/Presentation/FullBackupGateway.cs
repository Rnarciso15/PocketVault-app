// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.Core.Vaults;

namespace PocketVault.App.Presentation;

/// <summary>
/// O botão «Criar backup» ligado à sessão viva: resolve a sessão no momento do clique e delega no
/// serviço, que corre dentro dela. A página não vê chaves nem sessões.
/// </summary>
public sealed class SessionFullBackupGateway : IFullBackupCreation
{
    private readonly SessionFullBackupService _service;
    private readonly Func<IVaultSession?> _session;

    public SessionFullBackupGateway(SessionFullBackupService service, Func<IVaultSession?> session)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Task<FullBackupEstimate> EstimateAsync(CancellationToken cancellationToken = default) =>
        _service.EstimateAsync(cancellationToken);

    public Task<FullBackupSummary> CreateAsync(IProgress<long>? progress, CancellationToken cancellationToken = default) =>
        _session() is { } session
            ? _service.CreateAsync(session, progress, cancellationToken)
            : throw new VaultLockedException();

    public Task<FullBackupSummary> CreateExternalAsync(string destinationDirectory, IProgress<long>? progress,
        CancellationToken cancellationToken = default) =>
        _session() is { } session
            ? _service.CreateExternalAsync(session, destinationDirectory, progress, cancellationToken)
            : throw new VaultLockedException();
}
