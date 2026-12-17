// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Vault;

namespace PocketVault.UnitTests.Vault;

public sealed class DocumentContentLimitsTests
{
    [Theory]
    [InlineData(1, 1, 0, 95)]
    [InlineData(1_048_577, 2, 0, 1_048_670)]
    [InlineData(1_048_577, 2, 1, 95)]
    public void Expected_ciphertext_chunk_size_matches_plaintext_position(long totalBytes, int chunks, int index, long expected)
    {
        Assert.True(DocumentContentLimits.TryGetExpectedChunkCiphertextBytes(totalBytes, chunks, index, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(1, 1, -1)]
    [InlineData(1, 1, 1)]
    [InlineData(1_048_577, 1, 0)]
    [InlineData(1_048_577, 2, 2)]
    public void Expected_ciphertext_chunk_size_rejects_invalid_index_or_shape(long totalBytes, int chunks, int index)
    {
        Assert.False(DocumentContentLimits.TryGetExpectedChunkCiphertextBytes(totalBytes, chunks, index, out _));
    }
}
