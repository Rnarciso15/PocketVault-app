// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;

namespace PocketVault.Application.Recovery;

/// <summary>Estado transitório até a pessoa transcrever e confirmar o código completo.</summary>
public sealed class RecoveryKitPreparation : IDisposable
{
    private SensitiveBuffer? _key;
    private string? _recoveryCode;
    private int _committing;

    internal RecoveryKitPreparation(RecoveryKitState expected, RecoveryKitReplacement replacement,
        byte[] key, string recoveryCode, bool recoveryCompletion, DateTimeOffset expiresUtc)
    {
        Expected = expected ?? throw new ArgumentNullException(nameof(expected));
        Replacement = replacement ?? throw new ArgumentNullException(nameof(replacement));
        _key = new SensitiveBuffer(key ?? throw new ArgumentNullException(nameof(key)));
        _recoveryCode = recoveryCode ?? throw new ArgumentNullException(nameof(recoveryCode));
        IsRecoveryCompletion = recoveryCompletion;
        ExpiresUtc = expiresUtc;
    }

    internal RecoveryKitState Expected { get; }
    internal RecoveryKitReplacement Replacement { get; }
    internal bool IsRecoveryCompletion { get; }
    internal DateTimeOffset ExpiresUtc { get; }
    public string RecoveryCode => Volatile.Read(ref _recoveryCode) ?? throw new ObjectDisposedException(nameof(RecoveryKitPreparation));
    public bool IsDisposed => Volatile.Read(ref _key) is null;

    internal ReadOnlySpan<byte> Key => (Volatile.Read(ref _key) ?? throw new ObjectDisposedException(nameof(RecoveryKitPreparation))).Span;
    internal bool TryBeginCommit() => Interlocked.CompareExchange(ref _committing, 1, 0) == 0;
    internal void EndCommit() => Volatile.Write(ref _committing, 0);

    public void Dispose()
    {
        Interlocked.Exchange(ref _key, null)?.Dispose();
        Interlocked.Exchange(ref _recoveryCode, null);
    }

    public override string ToString() => "RecoveryKitPreparation { RecoveryCode = [redacted] }";
}
