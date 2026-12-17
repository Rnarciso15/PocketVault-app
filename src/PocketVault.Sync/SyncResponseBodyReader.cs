// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Documents;

namespace PocketVault.Sync;

/// <summary>Limites agregados das respostas que o Desktop aceita do serviço de sync.</summary>
public static class SyncResponseLimits
{
    /// <summary>Uma página de 16 envelopes máximos cabe no orçamento JSON de 32 MiB.</summary>
    public const int PageSize = 16;
    public const int PageJsonBytes = 32 * 1024 * 1024;
    public const int DocumentMetadataJsonBytes = ((SyncEnvelopeLimits.DocumentBytes + 2) / 3 * 4) + 1024;
    public const int DocumentChunkBytes = DocumentPolicy.ChunkSize + 4096;
}

/// <summary>Lê respostas remotas com orçamento de bytes, incluindo transferências sem Content-Length.</summary>
internal static class SyncResponseBodyReader
{
    public static async Task<BoundedSyncJsonDocument> ReadJsonAsync(HttpResponseMessage response, int maximumBytes,
        CancellationToken cancellationToken)
    {
        var body = await ReadAsync(response, maximumBytes, cancellationToken).ConfigureAwait(false);
        try
        {
            try { return new BoundedSyncJsonDocument(JsonDocument.Parse(body), body); }
            catch (JsonException) { throw Malformed(); }
        }
        catch
        {
            CryptographicOperations.ZeroMemory(body);
            throw;
        }
    }

    public static Task<byte[]> ReadBytesAsync(HttpResponseMessage response, int maximumBytes,
        CancellationToken cancellationToken) => ReadAsync(response, maximumBytes, cancellationToken);

    private static async Task<byte[]> ReadAsync(HttpResponseMessage response, int maximumBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (maximumBytes < 1) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        if (response.Content.Headers.ContentLength is { } length && (length <= 0 || length > maximumBytes))
            throw Malformed();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream(Math.Min(maximumBytes, 8192));
        var readBuffer = new byte[8192];
        try
        {
            while (true)
            {
                var remaining = maximumBytes - (int)buffer.Length;
                var requested = Math.Min(readBuffer.Length, remaining + 1);
                var read = await body.ReadAsync(readBuffer.AsMemory(0, requested), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                if (read > remaining) throw Malformed();
                buffer.Write(readBuffer, 0, read);
            }

            if (buffer.Length == 0) throw Malformed();
            return buffer.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(readBuffer);
            if (buffer.TryGetBuffer(out var segment) && segment.Array is { } bytes)
                CryptographicOperations.ZeroMemory(bytes.AsSpan(segment.Offset, (int)buffer.Length));
        }
    }

    private static SyncTransportException Malformed() =>
        new("The sync service answered with something else.");
}

internal sealed class BoundedSyncJsonDocument(JsonDocument document, byte[] backingBuffer) : IDisposable
{
    public JsonElement RootElement => document.RootElement;

    public void Dispose()
    {
        try { document.Dispose(); }
        finally { CryptographicOperations.ZeroMemory(backingBuffer); }
    }
}
