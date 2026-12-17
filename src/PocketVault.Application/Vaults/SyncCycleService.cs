// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>Executa uma ronda explícita: primeiro publica intenções, depois recebe alterações.</summary>
/// <remarks>
/// Não há retries escondidos nem loop em background. Uma falha deixa a outbox/cursor duráveis para
/// a próxima ronda, e cada metade volta a adquirir a sessão por si para não reentrar no seu gate.
/// </remarks>
public sealed class SyncCycleService
{
    private readonly SyncOutboxPushService _push;
    private readonly SyncRemotePullService _pull;

    public SyncCycleService(SyncOutboxPushService push, SyncRemotePullService pull)
    {
        _push = push ?? throw new ArgumentNullException(nameof(push));
        _pull = pull ?? throw new ArgumentNullException(nameof(pull));
    }

    public async Task<SyncCycleResult> SynchronizeOnceAsync(IVaultSession session, Guid vaultId,
        CancellationToken cancellationToken = default)
    {
        var push = await _push.PushAsync(session, vaultId, cancellationToken).ConfigureAwait(false);
        var pull = await _pull.PullUntilCurrentAsync(session, vaultId, cancellationToken).ConfigureAwait(false);
        return new SyncCycleResult(push, pull);
    }
}

/// <summary>Resultado seguro de uma ronda explícita, incluindo conflitos que requerem escolha.</summary>
public sealed record SyncCycleResult(SyncOutboxDispatchResult Push, SyncRemoteApplyBatch Pull);
