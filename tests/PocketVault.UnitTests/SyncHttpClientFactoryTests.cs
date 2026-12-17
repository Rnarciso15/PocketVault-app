// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncHttpClientFactoryTests
{
    [Fact]
    public void ItRequiresHttps()
    {
        Assert.Throws<ArgumentException>(() => SyncHttpClientFactory.Create(new Uri("http://pocketvault.invalid/"), new Credentials()));
    }

    [Fact]
    public void ItConfiguresTheClosedSyncClient()
    {
        using var client = SyncHttpClientFactory.Create(new Uri("https://pocketvault.invalid/root/"), new Credentials());

        Assert.Equal(new Uri("https://pocketvault.invalid/root/"), client.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(15), client.Timeout);
    }

    private sealed class Credentials : ISyncCredentialProvider
    {
        public ValueTask<SyncCredentialLease?> AcquireAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<SyncCredentialLease?>(null);
    }
}
