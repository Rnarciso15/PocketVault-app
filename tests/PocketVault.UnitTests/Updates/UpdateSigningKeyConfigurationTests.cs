// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class UpdateSigningKeyConfigurationTests
{
    [Theory]
    [InlineData("not-base64", "key-id")]
    [InlineData("", "key-id")]
    [InlineData("AQID", "key-id")]
    public void InvalidPinnedKeyConfigurationFailsClosedWithoutThrowing(string publicKey, string keyId)
    {
        var created = UpdateSigningKeyConfiguration.TryCreateKeyRing(publicKey, keyId, out var ring);

        Assert.False(created);
        Assert.False(ring.HasTrustedKeys);
    }

    [Fact]
    public void EmptyPinnedConfigurationIsValidButTrustsNoKeys()
    {
        Assert.True(UpdateSigningKeyConfiguration.TryCreateKeyRing("", "", out var ring));
        Assert.False(ring.HasTrustedKeys);
    }
}
