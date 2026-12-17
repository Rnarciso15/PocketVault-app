// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Core.Cryptography;

public sealed class SensitiveBuffer : IDisposable
{
    private byte[]? _buffer;

    public SensitiveBuffer(byte[] ownedBuffer)
    {
        _buffer = ownedBuffer ?? throw new ArgumentNullException(nameof(ownedBuffer));
    }

    public int Length => _buffer?.Length ?? 0;

    public ReadOnlySpan<byte> Span => _buffer ?? throw new ObjectDisposedException(nameof(SensitiveBuffer));

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null)
            CryptographicOperations.ZeroMemory(buffer);
    }
}

