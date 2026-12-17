// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;

namespace PocketVault.Web.Application.Beta;

/// <summary>Decide se o registo e os uploads estão abertos: interruptor de emergência e teto global de armazenamento.</summary>
public interface IBetaAccessGate
{
    Task<bool> RegistrationOpenAsync(CancellationToken cancellationToken);
    Task<bool> UploadsOpenAsync(CancellationToken cancellationToken);
    void Invalidate();
}

/// <summary>
/// O interruptor lê-se com cache curto e a soma de armazenamento serve apenas de pré-filtro. Reservas e escritas
/// validam o teto contabilístico sob lock SQL global. Falha fechada: se a leitura falhar, o acesso fica fechado.
/// </summary>
public sealed partial class BetaAccessGate(IBetaAccessStore store, TimeProvider? time = null, ILogger<BetaAccessGate>? logger = null) : IBetaAccessGate
{
    private static readonly TimeSpan LimitsTtl = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StorageTtl = TimeSpan.FromSeconds(30);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (BetaLimits Limits, DateTimeOffset At)? _limits;
    private (long Bytes, DateTimeOffset At)? _storage;
    private DateTimeOffset _lastFailureLog = DateTimeOffset.MinValue;

    public async Task<bool> RegistrationOpenAsync(CancellationToken cancellationToken) => await OpenAsync(cancellationToken).ConfigureAwait(false);

    public async Task<bool> UploadsOpenAsync(CancellationToken cancellationToken) => await OpenAsync(cancellationToken).ConfigureAwait(false);

    public void Invalidate()
    {
        _limits = null;
        _storage = null;
    }

    private async Task<bool> OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            var now = _time.GetUtcNow();
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_limits is not { } limits || now - limits.At >= LimitsTtl)
                    _limits = limits = (await store.GetLimitsAsync(cancellationToken).ConfigureAwait(false), now);
                if (limits.Limits.EmergencyStop) return false;
                if (_storage is not { } storage || now - storage.At >= StorageTtl)
                    _storage = storage = (await store.ReadStorageBytesAsync(cancellationToken).ConfigureAwait(false), now);
                return storage.Bytes < limits.Limits.MaxStorageBytes;
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            // Fecha o acesso, mas deixa rasto (no máximo um por minuto): sem isto uma falta de privilégios ou de base de dados
            // parecia «uploads em pausa» sem qualquer pista nos registos.
            var now = _time.GetUtcNow();
            if (logger is not null && now - _lastFailureLog >= TimeSpan.FromMinutes(1))
            {
                _lastFailureLog = now;
                GateFailed(logger, exception.GetType().Name);
            }
            return false;
        }
    }

    [LoggerMessage(EventId = 4540, EventName = "BetaAccessGateFailedClosed", Level = LogLevel.Warning,
        Message = "The beta access gate could not be evaluated and registration and uploads are closed ({FailureType}).")]
    private static partial void GateFailed(ILogger logger, string failureType);
}
