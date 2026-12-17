// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Backups;

/// <summary>
/// Agrupa alterações por cinco minutos (com um prazo máximo de trinta desde a primeira alteração pendente) e tenta
/// escrever apenas backups externos v2. O temporizador só cancela a <b>espera</b>: a criação do backup corre com o
/// token de encerramento do agendador, para que uma nova alteração a meio não aborte um backup em curso.
/// </summary>
public sealed class AutomaticBackupScheduler : IPostCommitBackupScheduler, IAsyncDisposable
{
    private static readonly TimeSpan GroupingWindow = TimeSpan.FromMinutes(5);
    /// <summary>Tecto desde a primeira alteração pendente: alterações contínuas não adiam o backup indefinidamente.</summary>
    private static readonly TimeSpan MaximumWait = TimeSpan.FromMinutes(30);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly IAutomaticBackupStateStore _stateStore;
    private readonly IExternalBackupDestinationStore _destinationStore;
    private readonly IFullBackupCreation _backups;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private readonly SemaphoreSlim _attemptGate = new(1, 1);
    private readonly object _timerSync = new();
    private CancellationTokenSource? _timerCancellation;
    private Task? _timerTask;
    private AutomaticBackupState? _volatileState;
    private bool _disposed;

    public AutomaticBackupScheduler(IAutomaticBackupStateStore stateStore,
        IExternalBackupDestinationStore destinationStore, IFullBackupCreation backups,
        TimeProvider? timeProvider = null)
    {
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _destinationStore = destinationStore ?? throw new ArgumentNullException(nameof(destinationStore));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public event Action<AutomaticBackupState>? StateChanged;

    public async Task ScheduleAsync(CancellationToken cancellationToken = default)
    {
        AutomaticBackupState next;
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await LoadStateLockedAsync(cancellationToken).ConfigureAwait(false);
            var now = _timeProvider.GetUtcNow();
            var first = current.HasPendingBackup ? current.FirstPendingUtc ?? now : now;
            var runAfter = now + GroupingWindow;
            var ceiling = first + MaximumWait;
            if (runAfter > ceiling) runAfter = ceiling;
            // A identidade da geração é o RunAfterUtc: avança um tick para que um backup manual já concluído
            // nunca dê por cobertas alterações posteriores (também quando o tecto já foi atingido).
            if (current.RunAfterUtc is { } previous && previous >= runAfter) runAfter = previous.AddTicks(1);
            next = new AutomaticBackupState(true, runAfter, first);
            await SaveStateLockedAsync(next, cancellationToken).ConfigureAwait(false);
        }
        finally { _stateGate.Release(); }

        Publish(next);
        ArmTimer(next.RunAfterUtc!.Value);
    }

    public Task RetryPendingAsync(CancellationToken cancellationToken = default) =>
        RetryPendingCoreAsync(cancellationToken, cancellationToken);

    public async Task RetryNowAsync(CancellationToken cancellationToken = default)
    {
        var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
        if (state.HasPendingBackup)
            await TryCreateAsync(force: true, cancellationToken, cancellationToken).ConfigureAwait(false);
    }

    private async Task RetryPendingCoreAsync(CancellationToken waitToken, CancellationToken backupToken)
    {
        var state = await GetStateAsync(waitToken).ConfigureAwait(false);
        if (!state.HasPendingBackup) { CancelTimer(); return; }
        if (state.RunAfterUtc is { } due && due > _timeProvider.GetUtcNow())
        {
            ArmTimer(due);
            return;
        }
        await TryCreateAsync(force: false, waitToken, backupToken).ConfigureAwait(false);
    }

    public async Task<AutomaticBackupState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await LoadStateLockedAsync(cancellationToken).ConfigureAwait(false); }
        finally { _stateGate.Release(); }
    }

    public async Task MarkExternalBackupCompletedAsync(AutomaticBackupState observedState,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observedState);
        if (!observedState.HasPendingBackup) return;
        AutomaticBackupState? cleared = null;
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await LoadStateLockedAsync(cancellationToken).ConfigureAwait(false);
            if (current == observedState)
            {
                cleared = AutomaticBackupState.Empty;
                await SaveStateLockedAsync(cleared, cancellationToken).ConfigureAwait(false);
            }
        }
        finally { _stateGate.Release(); }

        if (cleared is not null)
        {
            CancelTimer();
            Publish(cleared);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? timer;
        lock (_timerSync)
        {
            if (_disposed) return;
            _disposed = true;
            _shutdown.Cancel();
            _timerCancellation?.Cancel();
            timer = _timerTask;
        }
        if (timer is not null)
        {
            try { await timer.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        // Uma tentativa em curso pode pertencer a um temporizador anterior: espera que termine (o token de
        // encerramento já foi cancelado) antes de libertar os semáforos.
        try
        {
            await _attemptGate.WaitAsync().ConfigureAwait(false);
            _attemptGate.Release();
        }
        catch (ObjectDisposedException) { }
        _stateGate.Dispose();
        _attemptGate.Dispose();
        _shutdown.Dispose();
        lock (_timerSync) { _timerCancellation?.Dispose(); _timerCancellation = null; }
    }

    private async Task TryCreateAsync(bool force, CancellationToken cancellationToken, CancellationToken backupToken)
    {
        await _attemptGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await GetStateAsync(cancellationToken).ConfigureAwait(false);
            if (!current.HasPendingBackup) return;
            if (!force && current.RunAfterUtc is { } due && due > _timeProvider.GetUtcNow())
            {
                ArmTimer(due);
                return;
            }

            var destination = await _destinationStore.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(destination) || !Directory.Exists(destination))
            {
                await DeferRetryAsync(current, cancellationToken).ConfigureAwait(false);
                return;
            }

            try
            {
                await _backups.CreateExternalAsync(destination, progress: null, backupToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or InvalidDataException or VaultLockedException or ApplicationShuttingDownException)
            {
                await DeferRetryAsync(current, cancellationToken).ConfigureAwait(false);
                return;
            }

            AutomaticBackupState? cleared = null;
            await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var latest = await LoadStateLockedAsync(cancellationToken).ConfigureAwait(false);
                if (latest == current)
                {
                    cleared = AutomaticBackupState.Empty;
                    await SaveStateLockedAsync(cleared, cancellationToken).ConfigureAwait(false);
                }
                else if (latest.HasPendingBackup && latest.RunAfterUtc is { } nextDue)
                {
                    ArmTimer(nextDue);
                }
            }
            finally { _stateGate.Release(); }

            if (cleared is not null)
            {
                CancelTimer();
                Publish(cleared);
            }
        }
        finally { _attemptGate.Release(); }
    }

    private void ArmTimer(DateTimeOffset dueUtc)
    {
        lock (_timerSync)
        {
            if (_disposed) return;
            _timerCancellation?.Cancel();
            _timerCancellation?.Dispose();
            _timerCancellation = new CancellationTokenSource();
            _timerTask = RunTimerAsync(dueUtc, _timerCancellation.Token, _shutdown.Token);
        }
    }

    private async Task RunTimerAsync(DateTimeOffset dueUtc, CancellationToken timerToken, CancellationToken shutdownToken)
    {
        try
        {
            // O token do temporizador cancela só a espera (uma nova alteração rearma-o); a tentativa e o backup
            // seguem com o token de encerramento e nunca são abortados por um rearmar.
            var delay = dueUtc - _timeProvider.GetUtcNow();
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, _timeProvider, timerToken).ConfigureAwait(false);
            await RetryPendingCoreAsync(shutdownToken, shutdownToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timerToken.IsCancellationRequested || shutdownToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    private void CancelTimer()
    {
        lock (_timerSync)
        {
            _timerCancellation?.Cancel();
            _timerCancellation?.Dispose();
            _timerCancellation = null;
            _timerTask = null;
        }
    }

    private void Publish(AutomaticBackupState state) => StateChanged?.Invoke(state);

    private async Task DeferRetryAsync(AutomaticBackupState observed, CancellationToken cancellationToken)
    {
        AutomaticBackupState latest;
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            latest = await LoadStateLockedAsync(cancellationToken).ConfigureAwait(false);
            if (latest == observed)
            {
                latest = new AutomaticBackupState(true, _timeProvider.GetUtcNow() + GroupingWindow,
                    observed.FirstPendingUtc);
                await SaveStateLockedAsync(latest, cancellationToken).ConfigureAwait(false);
            }
        }
        finally { _stateGate.Release(); }

        Publish(latest);
        if (latest.HasPendingBackup && latest.RunAfterUtc is { } due) ArmTimer(due);
    }

    private async Task<AutomaticBackupState> LoadStateLockedAsync(CancellationToken cancellationToken) =>
        _volatileState ?? await _stateStore.LoadAsync(cancellationToken).ConfigureAwait(false);

    private async Task SaveStateLockedAsync(AutomaticBackupState state, CancellationToken cancellationToken)
    {
        try
        {
            await _stateStore.SaveAsync(state, cancellationToken).ConfigureAwait(false);
            _volatileState = null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // O commit do cofre já aconteceu: mantém a tentativa em memória sem transformar o save em erro falso.
            _volatileState = state;
        }
    }
}
