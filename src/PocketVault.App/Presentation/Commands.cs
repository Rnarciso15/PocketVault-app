// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace PocketVault.App;

public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => execute(parameter);
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Observable, single-flight async UI command with delayed busy presentation.</summary>
public sealed class AsyncRelayCommand : ICommand, INotifyPropertyChanged
{
    private readonly Func<object?, CancellationToken, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private readonly Func<object?, Task<bool>>? _confirm;
    private readonly TimeSpan _busyDelay;
    private readonly object _executionGate = new();
    private CancellationTokenSource? _executionCancellation;
    private int _running;
    private long _execution;
    private bool _isBusyVisible;

    /// <param name="confirm">
    /// Runs before the work starts and cancels it by returning false. It is awaited outside
    /// the busy presentation so a button never claims "A eliminar..." while it is still only
    /// asking, but inside the single-flight guard so a second click cannot open a second dialog.
    /// </param>
    public AsyncRelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null, TimeSpan? busyDelay = null, Func<object?, Task<bool>>? confirm = null)
        : this((parameter, _) => execute(parameter), canExecute, busyDelay, confirm)
    {
        ArgumentNullException.ThrowIfNull(execute);
    }

    public AsyncRelayCommand(Func<object?, CancellationToken, Task> execute, Func<object?, bool>? canExecute = null,
        TimeSpan? busyDelay = null, Func<object?, Task<bool>>? confirm = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
        _confirm = confirm;
        _busyDelay = busyDelay ?? TimeSpan.FromMilliseconds(175);
    }

    public event EventHandler? CanExecuteChanged;
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsExecuting => Volatile.Read(ref _running) != 0;
    public bool IsBusyVisible { get => _isBusyVisible; private set => Set(ref _isBusyVisible, value); }
    public bool CanExecute(object? parameter) => !IsExecuting && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object? parameter)
    {
        try { await ExecuteAsync(parameter); }
        catch (OperationCanceledException) { }
        catch { /* Feature methods convert expected failures to sanitized UI state. */ }
    }

    public async Task ExecuteAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanExecute(parameter) || Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
        var execution = Interlocked.Increment(ref _execution);
        using var executionCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_executionGate) _executionCancellation = executionCancellation;
        Changed(nameof(IsExecuting));
        NotifyCanExecuteChanged();
        // Cancelled in the finally so a fast operation does not leave a timer running for the
        // rest of the delay, still able to reveal a busy state after the work has finished.
        using var busyDelay = new CancellationTokenSource();
        try
        {
            if (_confirm is not null && !await _confirm(parameter)) return;
            executionCancellation.Token.ThrowIfCancellationRequested();
            _ = RevealBusyAfterDelayAsync(execution, busyDelay.Token);
            await _execute(parameter, executionCancellation.Token);
        }
        finally
        {
            lock (_executionGate)
                if (ReferenceEquals(_executionCancellation, executionCancellation)) _executionCancellation = null;
            busyDelay.Cancel();
            Interlocked.Increment(ref _execution);
            IsBusyVisible = false;
            Interlocked.Exchange(ref _running, 0);
            Changed(nameof(IsExecuting));
            NotifyCanExecuteChanged();
        }
    }

    public void Cancel()
    {
        CancellationTokenSource? cancellation;
        lock (_executionGate) cancellation = _executionCancellation;
        try { cancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    private async Task RevealBusyAfterDelayAsync(long execution, CancellationToken cancellation)
    {
        try { await Task.Delay(_busyDelay, cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        if (!cancellation.IsCancellationRequested && execution == Volatile.Read(ref _execution) && IsExecuting) IsBusyVisible = true;
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name);
    }
}
