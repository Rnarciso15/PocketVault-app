// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Documents;

namespace PocketVault.UnitTests;

/// <summary>
/// Desktop half of the streaming-SHA-256 oracle (ADR-0036): the browser test (<c>streaming-sha256-test.mjs</c>)
/// hashes the same frozen plaintext, chunked at <see cref="DocumentPolicy.ChunkSize"/>, with @noble/hashes,
/// and both must reach the same digest because either side may upload or download a document.
/// </summary>
/// <remarks>The two sides are tied only by one frozen expected digest pasted into both test files.</remarks>
public sealed class StreamingSha256OracleTests
{
    private const int FrozenSize = 2 * 1024 * 1024 + 1024 * 1024 / 2; // 2.5 MiB: not a whole number of chunks.
    private const string FrozenSha256Hex = "a1a81b0201e686d9d62a38c2121217a3d25fe66bf3747a8df8b6de1b1c1ac91b";

    /// <summary>The exact same formula <c>PvDocFormatTests.Content</c> uses, so the two frozen vectors in this
    /// repository stay generated the same way; reused here rather than shared, because the .mjs side has to
    /// generate the identical bytes from its own formula anyway and a shared helper could not cross that gap.</summary>
    private static byte[] FrozenContent()
    {
        var content = new byte[FrozenSize];
        for (var index = 0; index < FrozenSize; index++) content[index] = (byte)(index * 31 + 7);
        return content;
    }

    [Fact]
    public void FrozenVectorMatchesWholeBufferDigest()
    {
        var digest = SHA256.HashData(FrozenContent());
        Assert.Equal(FrozenSha256Hex, Convert.ToHexStringLower(digest));
    }

    [Fact]
    public void FrozenVectorMatchesIncrementalDigestAtTheRealChunkSize()
    {
        // The same split PvDocFormat.WriteAsync feeds its own IncrementalHash while it writes: two full
        // 1 MiB blocks and one short one, in order, never the whole buffer at once.
        var content = FrozenContent();
        using var incremental = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var offset = 0; offset < content.Length; offset += DocumentPolicy.ChunkSize)
        {
            var length = Math.Min(DocumentPolicy.ChunkSize, content.Length - offset);
            incremental.AppendData(content, offset, length);
        }
        Assert.Equal(FrozenSha256Hex, Convert.ToHexStringLower(incremental.GetHashAndReset()));
    }

    [Fact]
    public void ChunkSizeDoesNotChangeTheDigest()
    {
        var content = FrozenContent();
        using var incremental = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        const int arbitraryChunk = 777;
        for (var offset = 0; offset < content.Length; offset += arbitraryChunk)
        {
            var length = Math.Min(arbitraryChunk, content.Length - offset);
            incremental.AppendData(content, offset, length);
        }
        Assert.Equal(FrozenSha256Hex, Convert.ToHexStringLower(incremental.GetHashAndReset()));
    }
}
