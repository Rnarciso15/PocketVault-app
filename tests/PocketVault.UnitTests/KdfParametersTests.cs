// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;

namespace PocketVault.UnitTests;

public sealed class KdfParametersTests
{
    [Fact]
    public void RecommendedParametersAreValid() => KdfParameters.Recommended.Validate();

    [Theory]
    [InlineData(65535, 3, 4)]
    [InlineData(262144, 0, 4)]
    [InlineData(262144, 3, 0)]
    [InlineData(1048577, 3, 4)]
    public void UnsafeParametersAreRejected(int memory, int iterations, int parallelism) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new KdfParameters(memory, iterations, parallelism).Validate());
}

