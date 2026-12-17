// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.Concurrent;
using PocketVault.Core.Lifecycle;

namespace PocketVault.Application.Lifecycle;

public sealed class ApplicationOperationCoordinator : IApplicationOperationCoordinator, IDisposable
{
    private readonly TimeProvider _timeProvider;
    private readonly object _sync = new();
    private readonly CancellationTokenSource _nonEssentialShutdown = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _exclusiveGates = new(StringComparer.Ordinal);
    private TaskCompletionSource _drained = CompletedSource();
    private int _activeOperations;
    private bool _isShuttingDown;
    private bool _disposed;
    private Task? _shutdownTask;

    public ApplicationOperationCoordinator(TimeProvider? timeProvider = null) =>
        _timeProvider = timeProvider ?? TimeProvider.System;

    public bool IsShuttingDown
    {
        get { lock (_sync) return _isShuttingDown; }
    }

    public Task ExecuteAsync(ApplicationOperationOptions options, Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) =>
        ExecuteAsync(options, async token => { await operation(token); return true; }, cancellationToken);

    public async Task<T> ExecuteAsync<T>(ApplicationOperationOptions options, Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(operation);
        if (string.IsNullOrWhiteSpace(options.Name)) throw new ArgumentException("An operation name is required.", nameof(options));

        RegisterOperation();
        SemaphoreSlim? exclusiveGate = null;
        var gateAcquired = false;
        using var linked = options.Criticality == ApplicationOperationCriticality.NonEssential
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _nonEssentialShutdown.Token)
            : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(options.ExclusiveGroup))
            {
                exclusiveGate = _exclusiveGates.GetOrAdd(options.ExclusiveGroup, static _ => new SemaphoreSlim(1, 1));
                await exclusiveGate.WaitAsync(linked.Token).ConfigureAwait(false);
                gateAcquired = true;
            }
            return await operation(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            if (gateAcquired) exclusiveGate!.Release();
            CompleteOperation();
        }
    }

    public bool BeginShutdown()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (_isShuttingDown) return false;
            _isShuttingDown = true;
        }
        _nonEssentialShutdown.Cancel();
        return true;
    }

    public async Task WaitForDrainAsync(CancellationToken cancellationToken = default)
    {
        Task drain;
        lock (_sync)
        {
            ThrowIfDisposed();
            if (!_isShuttingDown) throw new InvalidOperationException("Shutdown must begin before waiting for operations to drain.");
            drain = _drained.Task;
        }
        await drain.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task ShutdownAsync(Func<Task> releaseSessionAsync, Func<Task> releaseServicesAsync, TimeSpan? drainTimeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(releaseSessionAsync);
        ArgumentNullException.ThrowIfNull(releaseServicesAsync);
        if (drainTimeout is { } timeout && timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(drainTimeout));
        BeginShutdown();
        lock (_sync)
        {
            ThrowIfDisposed();
            return _shutdownTask ??= ShutdownCoreAsync(releaseSessionAsync, releaseServicesAsync, drainTimeout, cancellationToken);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            if (_activeOperations != 0) throw new InvalidOperationException("The operation coordinator cannot be disposed while operations are active.");
            _disposed = true;
        }
        _nonEssentialShutdown.Dispose();
        foreach (var gate in _exclusiveGates.Values) gate.Dispose();
    }

    private void RegisterOperation()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (_isShuttingDown) throw new ApplicationShuttingDownException();
            if (_activeOperations++ == 0) _drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void CompleteOperation()
    {
        TaskCompletionSource? drained = null;
        lock (_sync)
        {
            if (--_activeOperations == 0) drained = _drained;
        }
        drained?.TrySetResult();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// Dreno, libertação da sessão e libertação dos serviços — os três dentro do mesmo prazo.
    /// </summary>
    /// <remarks>
    /// O prazo cobre os três passos: <c>VaultSession.LockAsync</c> espera pelo portão sem limite, e uma
    /// operação presa em I/O para um volume que saiu deixaria a saída ao watchdog. O orçamento é
    /// <b>um só, partilhado</b>; cada passo é sempre iniciado, e o orçamento decide só se se espera
    /// (a revogação e a limpeza das chaves já aconteceram antes).
    /// </remarks>
    private async Task ShutdownCoreAsync(Func<Task> releaseSessionAsync, Func<Task> releaseServicesAsync, TimeSpan? drainTimeout, CancellationToken cancellationToken)
    {
        var startedAt = drainTimeout is null ? 0 : _timeProvider.GetTimestamp();
        TimeSpan? Remaining() => drainTimeout is { } budget ? budget - _timeProvider.GetElapsedTime(startedAt) : null;

        await WithinBudgetAsync(WaitForDrainAsync(cancellationToken), Remaining(), _timeProvider).ConfigureAwait(false);
        await WithinBudgetAsync(releaseSessionAsync(), Remaining(), _timeProvider).ConfigureAwait(false);
        await WithinBudgetAsync(releaseServicesAsync(), Remaining(), _timeProvider).ConfigureAwait(false);
    }

    /// <summary>Espera pelo que restar do orçamento, e segue em frente se ele acabar.</summary>
    private static async Task WithinBudgetAsync(Task work, TimeSpan? remaining, TimeProvider timeProvider)
    {
        if (remaining is not { } budget) { await work.ConfigureAwait(false); return; }
        if (budget <= TimeSpan.Zero) { Observe(work); return; }
        try { await work.WaitAsync(budget, timeProvider).ConfigureAwait(false); }
        catch (TimeoutException) { Observe(work); }
    }

    /// <summary>Observa a falha do passo que ficou para trás, para não surgir como exceção sem dono no finalizador.</summary>
    private static void Observe(Task work) =>
        _ = work.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private static TaskCompletionSource CompletedSource()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }
}
