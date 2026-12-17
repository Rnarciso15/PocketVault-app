// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;
using PocketVault.Application.Security;

namespace PocketVault.UnitTests;

public sealed class ClipboardOwnershipServiceTests
{
    [Fact]
    public async Task ClearsOnlyWhenPocketVaultStillOwnsTheClipboard()
    {
        var backend = new FakeClipboardBackend();
        await using var service = new ClipboardOwnershipService(backend);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromMinutes(1));
        backend.ReplaceByAnotherApplication();
        await service.ClearIfOwnedAsync();
        Assert.Equal(0, backend.ClearCalls);
    }

    [Fact]
    public async Task ClearsTheClipboardWhenTheSequenceStillMatches()
    {
        var backend = new FakeClipboardBackend();
        await using var service = new ClipboardOwnershipService(backend);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromMinutes(1));
        await service.ClearIfOwnedAsync();
        Assert.Equal(1, backend.ClearCalls);
    }

    [Fact]
    public async Task RetriesClearAfterATransientFailureWhileOwnershipRemains()
    {
        var backend = new FakeClipboardBackend { FailedClearAttempts = 1 };
        var service = new ClipboardOwnershipService(backend, retryDelay: (_, _) => Task.CompletedTask);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromMinutes(1));

        await service.ClearIfOwnedAsync();

        Assert.Equal(2, backend.ClearCalls);
        Assert.False(backend.HasText);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task DisposeRetriesClearAfterATransientFailure()
    {
        var backend = new FakeClipboardBackend { FailedClearAttempts = 1 };
        var service = new ClipboardOwnershipService(backend, retryDelay: (_, _) => Task.CompletedTask);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromMinutes(1));

        await service.DisposeAsync();

        Assert.Equal(2, backend.ClearCalls);
        Assert.False(backend.HasText);
    }

    [Fact]
    public async Task StopsRetryingWhenAnotherApplicationReplacesTheClipboard()
    {
        var backend = new FakeClipboardBackend { FailedClearAttempts = 1, ReplaceAfterFailedClear = true };
        var service = new ClipboardOwnershipService(backend, retryDelay: (_, _) => Task.CompletedTask);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromMinutes(1));

        await service.ClearIfOwnedAsync();

        Assert.Equal(1, backend.ClearCalls);
        Assert.True(backend.HasText);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task ClearRetriesAreBoundedAndOwnershipCanBeRetriedLater()
    {
        var backend = new FakeClipboardBackend { FailEveryClear = true };
        var service = new ClipboardOwnershipService(backend, retryDelay: (_, _) => Task.CompletedTask);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromMinutes(1));

        await service.ClearIfOwnedAsync();
        Assert.Equal(3, backend.ClearCalls);
        Assert.True(backend.HasText);

        backend.FailEveryClear = false;
        await service.ClearIfOwnedAsync();
        Assert.Equal(4, backend.ClearCalls);
        Assert.False(backend.HasText);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task ExplicitClearRetryDoesNotClearANewerPocketVaultCopy()
    {
        var backend = new FakeClipboardBackend { FailedClearAttempts = 1 };
        var retryDelays = new ControlledDelays();
        await using var service = new ClipboardOwnershipService(backend, retryDelay: retryDelays.WaitAsync);
        await service.CopyAsync("first".AsMemory(), TimeSpan.FromMinutes(1));

        var firstClear = service.ClearIfOwnedAsync();
        Assert.Equal(1, backend.ClearCalls);
        await service.CopyAsync("second".AsMemory(), TimeSpan.FromMinutes(1));
        retryDelays.CompleteFirst();
        await firstClear;

        Assert.Equal(1, backend.ClearCalls);
        Assert.True(backend.HasText);
    }

    [Fact]
    public async Task AnOlderExpiryCannotClearANewerCopy()
    {
        var backend = new FakeClipboardBackend();
        var delays = new ControlledDelays();
        await using var service = new ClipboardOwnershipService(backend, delays.WaitAsync);
        await service.CopyAsync("first".AsMemory(), TimeSpan.FromSeconds(30));
        await service.CopyAsync("second".AsMemory(), TimeSpan.FromMinutes(1));

        // A espera da primeira cópia termina depois de a segunda já ter substituído o conteúdo (sem depender de Task.Delay reais).
        delays.CompleteFirst();

        Assert.Equal(0, backend.ClearCalls);
    }

    [Fact]
    public async Task TheCurrentExpiryStillClearsWhenItArrives()
    {
        var backend = new FakeClipboardBackend();
        var delays = new ControlledDelays();
        await using var service = new ClipboardOwnershipService(backend, delays.WaitAsync);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromSeconds(30));

        delays.CompleteAll();

        Assert.Equal(1, backend.ClearCalls);
    }

    [Fact]
    public async Task ExpiryKeepsRetryingAfterAFullBatchUntilClearSucceeds()
    {
        var backend = new FakeClipboardBackend { FailEveryClear = true };
        var expiryDelays = new ControlledDelays();
        var retryDelays = new ControlledDelays();
        await using var service = new ClipboardOwnershipService(backend, expiryDelays.WaitAsync,
            (delay, token) => delay == TimeSpan.FromSeconds(1)
                ? retryDelays.WaitAsync(delay, token)
                : Task.CompletedTask);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromSeconds(30));

        expiryDelays.CompleteFirst();
        Assert.Equal(3, backend.ClearCalls);

        backend.FailEveryClear = false;
        retryDelays.CompleteFirst();
        await backend.WaitForClearCallsAsync(4).WaitAsync(TimeSpan.FromSeconds(2));
        await backend.WaitForSuccessfulClearAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(4, backend.ClearCalls);
        Assert.False(backend.HasText);
    }

    [Fact]
    public async Task NewCopyCancelsThePreviousExpiryRetryLoop()
    {
        var backend = new FakeClipboardBackend { FailEveryClear = true };
        var expiryDelays = new ControlledDelays();
        var retryDelay = new CancellableDelay();
        await using var service = new ClipboardOwnershipService(backend, expiryDelays.WaitAsync,
            (delay, token) => delay == TimeSpan.FromSeconds(1)
                ? retryDelay.WaitAsync(delay, token)
                : Task.CompletedTask);
        await service.CopyAsync("first".AsMemory(), TimeSpan.FromSeconds(30));

        expiryDelays.CompleteFirst();
        Assert.Equal(3, backend.ClearCalls);
        Assert.False(retryDelay.WasCancelled);

        var firstSequence = backend.SequenceNumber;
        await service.CopyAsync("second".AsMemory(), TimeSpan.FromMinutes(1));

        Assert.True(retryDelay.WasCancelled);
        Assert.NotEqual(firstSequence, backend.SequenceNumber);
        Assert.Equal(3, backend.ClearCalls);
    }

    [Fact]
    public async Task ExpiryRetryStopsWhenAnotherApplicationReplacesTheClipboard()
    {
        var backend = new FakeClipboardBackend { FailEveryClear = true };
        var expiryDelays = new ControlledDelays();
        var retryDelays = new ControlledDelays();
        await using var service = new ClipboardOwnershipService(backend, expiryDelays.WaitAsync,
            (delay, token) => delay == TimeSpan.FromSeconds(1)
                ? retryDelays.WaitAsync(delay, token)
                : Task.CompletedTask);
        await service.CopyAsync("synthetic".AsMemory(), TimeSpan.FromSeconds(30));

        expiryDelays.CompleteFirst();
        Assert.Equal(3, backend.ClearCalls);
        backend.ReplaceByAnotherApplication();
        retryDelays.CompleteFirst();

        Assert.Equal(3, backend.ClearCalls);
        Assert.True(backend.HasText);
    }


    /// <summary>
    /// Substitui a espera real. Nenhum teste deste ficheiro depende do relógio da máquina.
    /// </summary>
    /// <remarks>
    /// Não observa o cancelamento de propósito: o serviço também recusa a espera antiga pela sequência, e só assim se exercita.
    /// </remarks>
    private sealed class ControlledDelays
    {
        private readonly List<TaskCompletionSource> _pending = [];

        public Task WaitAsync(TimeSpan lifetime, CancellationToken cancellationToken)
        {
            var completion = new TaskCompletionSource();
            lock (_pending) _pending.Add(completion);
            return completion.Task;
        }

        public void CompleteFirst() => Complete(single: true);
        public void CompleteAll() => Complete(single: false);

        private void Complete(bool single)
        {
            TaskCompletionSource[] pending;
            lock (_pending)
            {
                pending = single && _pending.Count > 0 ? [_pending[0]] : [.. _pending];
                foreach (var completion in pending) _pending.Remove(completion);
            }
            // Sem RunContinuationsAsynchronously a continuação corre dentro do TrySetResult, tornando a asserção seguinte determinística.
            foreach (var completion in pending) completion.TrySetResult();
        }
    }

    private sealed class CancellableDelay
    {
        private TaskCompletionSource? _pending;
        public bool WasCancelled { get; private set; }

        public Task WaitAsync(TimeSpan lifetime, CancellationToken cancellationToken)
        {
            var completion = new TaskCompletionSource();
            _pending = completion;
            cancellationToken.Register(() =>
            {
                WasCancelled = true;
                completion.TrySetCanceled(cancellationToken);
            });
            return completion.Task;
        }
    }

    private sealed class FakeClipboardBackend : IClipboardBackend
    {
        private long _sequence;
        private int _clearCalls;
        private int _failedClearAttempts;
        private readonly object _clearCallsSync = new();
        private readonly Dictionary<int, TaskCompletionSource> _clearCallWaiters = [];
        private readonly TaskCompletionSource _successfulClear = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ClearCalls => Volatile.Read(ref _clearCalls);
        public int FailedClearAttempts { get => _failedClearAttempts; set => _failedClearAttempts = value; }
        public bool FailEveryClear { get; set; }
        public bool ReplaceAfterFailedClear { get; set; }
        public bool HasText { get; private set; }
        public long SequenceNumber => _sequence;
        public long SetText(ReadOnlySpan<char> value) { HasText = true; return ++_sequence; }
        public bool Clear(long expectedSequence)
        {
            if (_sequence != expectedSequence) return false;
            RecordClearCall();
            if (FailEveryClear || _failedClearAttempts > 0)
            {
                if (_failedClearAttempts > 0) _failedClearAttempts--;
                if (ReplaceAfterFailedClear) ReplaceByAnotherApplication();
                return false;
            }
            HasText = false;
            ++_sequence;
            _successfulClear.TrySetResult();
            return true;
        }
        public void ReplaceByAnotherApplication() { HasText = true; ++_sequence; }

        public Task WaitForSuccessfulClearAsync() => _successfulClear.Task;

        public Task WaitForClearCallsAsync(int count)
        {
            lock (_clearCallsSync)
            {
                if (_clearCalls >= count) return Task.CompletedTask;
                if (!_clearCallWaiters.TryGetValue(count, out var waiter))
                    _clearCallWaiters[count] = waiter = new TaskCompletionSource();
                return waiter.Task;
            }
        }

        private void RecordClearCall()
        {
            TaskCompletionSource? waiter;
            lock (_clearCallsSync)
            {
                var count = ++_clearCalls;
                _clearCallWaiters.Remove(count, out waiter);
            }
            waiter?.TrySetResult();
        }
    }
}
