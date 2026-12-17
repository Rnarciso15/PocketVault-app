// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;

namespace PocketVault.Application.Security;

public sealed class ClipboardOwnershipService : IClipboardService
{
    private static readonly TimeSpan ClearRetryDelay = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan ExpiryRetryCadence = TimeSpan.FromSeconds(1);
    private const int MaximumClearAttempts = 3;
    private readonly IClipboardBackend _backend;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<TimeSpan, CancellationToken, Task> _retryDelay;
    private readonly object _sync = new();
    private CancellationTokenSource? _expiry;
    private long? _ownedSequence;
    private bool _disposed;

    /// <summary>
    /// O atraso é injetável (não um <c>IClock</c>: o que decide é a espera, não ler a hora); em produção
    /// é <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
    /// </summary>
    public ClipboardOwnershipService(IClipboardBackend backend,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _delay = delay ?? Task.Delay;
        _retryDelay = retryDelay ?? Task.Delay;
    }

    public Task CopyAsync(ReadOnlyMemory<char> value, TimeSpan lifetime, CancellationToken cancellationToken = default)
    {
        if (value.IsEmpty) throw new ArgumentException("Clipboard content is required.", nameof(value));
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromMinutes(5)) throw new ArgumentOutOfRangeException(nameof(lifetime));
        cancellationToken.ThrowIfCancellationRequested();
        CancellationTokenSource expiry;
        long ownedSequence;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            // Primeiro escreve: se SetText falhar, o prazo da cópia anterior continua a valer (a password antiga não fica sem temporizador).
            ownedSequence = _backend.SetText(value.Span);
            _expiry?.Cancel();
            _expiry?.Dispose();
            _ownedSequence = ownedSequence;
            expiry = _expiry = new CancellationTokenSource();
        }
        _ = ExpireAsync(lifetime, expiry.Token, ownedSequence);
        return Task.CompletedTask;
    }

    public Task ClearIfOwnedAsync()
    {
        long? expectedSequence;
        lock (_sync) expectedSequence = _ownedSequence;
        return expectedSequence is long sequence
            ? ClearIfOwnedAsync(CancellationToken.None, sequence)
            : Task.CompletedTask;
    }

    /// <returns>True when cleared or no longer owned; false when another bounded batch may retry.</returns>
    private async Task<bool> ClearIfOwnedAsync(CancellationToken cancellationToken, long? expectedSequence)
    {
        for (var attempt = 0; attempt < MaximumClearAttempts; attempt++)
        {
            lock (_sync)
            {
                if (_ownedSequence is not long sequence) return true;
                if (expectedSequence is long expected && sequence != expected) return true;
                if (_backend.SequenceNumber != sequence)
                {
                    _ownedSequence = null;
                    return true;
                }

                if (_backend.Clear(sequence))
                {
                    _ownedSequence = null;
                    return true;
                }

                // A failed clear is retryable only while the clipboard still has our sequence.
                if (_backend.SequenceNumber != sequence)
                {
                    _ownedSequence = null;
                    return true;
                }
            }

            if (attempt + 1 < MaximumClearAttempts)
                await _retryDelay(ClearRetryDelay, cancellationToken).ConfigureAwait(false);
        }
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? expiry;
        lock (_sync)
        {
            _disposed = true;
            expiry = _expiry;
            _expiry = null;
        }
        expiry?.Cancel();
        if (expiry is not null) expiry.Dispose();
        _ = await ClearIfOwnedAsync(CancellationToken.None, expectedSequence: null).ConfigureAwait(false);
    }

    private async Task ExpireAsync(TimeSpan lifetime, CancellationToken cancellationToken, long ownedSequence)
    {
        try
        {
            await _delay(lifetime, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                if (await ClearIfOwnedAsync(cancellationToken, ownedSequence).ConfigureAwait(false)) return;
                await _retryDelay(ExpiryRetryCadence, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }
}
