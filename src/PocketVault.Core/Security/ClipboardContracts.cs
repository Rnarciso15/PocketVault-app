// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Security;

public interface IClipboardBackend
{
    long SetText(ReadOnlySpan<char> value);
    long SequenceNumber { get; }
    /// <summary>Limpa apenas se a sequência atual ainda corresponder à sequência indicada.</summary>
    bool Clear(long expectedSequence);
}

public interface IClipboardService : IAsyncDisposable
{
    Task CopyAsync(ReadOnlyMemory<char> value, TimeSpan lifetime, CancellationToken cancellationToken = default);
    Task ClearIfOwnedAsync();
}
