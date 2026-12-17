// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;

namespace PocketVault.Web.Application.Beta;

/// <summary>
/// Protege a base dos varrimentos de reconciliação: uma só verificação em voo (single-flight), resultado reutilizado durante
/// <see cref="DefaultLifetime"/> e uma pausa curta depois de uma falha. O aviso de divergência sai no máximo uma vez por minuto.
/// Uma duração zero desliga a cache (os testes e a operação manual precisam de leituras frescas).
/// </summary>
public sealed class CachedCloudStorageReconciliation(ICloudStorageReconciliation inner, TimeProvider time, TimeSpan? lifetime = null,
    ILogger? logger = null) : ICloudStorageReconciliation
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(1);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _lifetime = lifetime ?? DefaultLifetime;
    private CloudStorageReconciliation? _cached;
    private DateTimeOffset _cachedAt;
    private DateTimeOffset _failedAt = DateTimeOffset.MinValue;
    private DateTimeOffset _warnedAt = DateTimeOffset.MinValue;

    public async Task<CloudStorageReconciliation> CheckAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            if (_lifetime > TimeSpan.Zero && _cached is not null && now - _cachedAt < _lifetime) return _cached;
            if (_lifetime > TimeSpan.Zero && now - _failedAt < FailureCooldown)
                throw new InvalidOperationException("The storage reconciliation is cooling down after a failure.");

            CloudStorageReconciliation result;
            try { result = await inner.CheckAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                _failedAt = time.GetUtcNow();
                throw;
            }

            _cached = result;
            _cachedAt = time.GetUtcNow();
            if (result.Status == CloudStorageReconciliationStatus.Drift && _cachedAt - _warnedAt >= WarningInterval)
            {
                _warnedAt = _cachedAt;
                logger?.LogWarning(new EventId(4550, "CloudStorageCounterDrift"),
                    "O contador global de armazenamento diverge da soma dos dados; executar --recount-storage com o Server parado.");
            }
            return result;
        }
        finally { _gate.Release(); }
    }
}
