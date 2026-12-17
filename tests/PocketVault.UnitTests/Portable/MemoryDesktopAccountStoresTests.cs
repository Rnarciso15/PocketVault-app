// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
#if POCKETVAULT_PORTABLE
using PocketVault.Application.Accounts;
using PocketVault.Infrastructure.Accounts;
using Xunit;

namespace PocketVault.UnitTests.Portable;

public sealed class MemoryDesktopAccountStoresTests
{
    [Fact]
    public async Task Credential_store_keeps_state_only_in_memory_and_clears()
    {
        var store = new MemoryDesktopAccountCredentialStore();
        var id = await store.GetOrCreateDeviceIdAsync(default);
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(id, await store.GetOrCreateDeviceIdAsync(default));
        Assert.Null(await store.LoadAsync(default));
        var credential = new DesktopAccountCredential(id, "tok", DateTimeOffset.UtcNow.AddDays(1));
        await store.SaveAsync(credential, default);
        Assert.Equal(credential, await store.LoadAsync(default));
        await store.ClearCredentialAsync(default);
        Assert.Null(await store.LoadAsync(default));
        // Uma instância nova (nova execução) começa vazia: nada persistiu.
        Assert.Null(await new MemoryDesktopAccountCredentialStore().LoadAsync(default));
    }

    [Fact]
    public async Task Activation_store_round_trips_in_memory_only()
    {
        var store = new MemoryDesktopActivationStore();
        var record = new DesktopActivationRecord(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        await store.SaveAsync(record, default);
        Assert.Equal(record, await store.LoadAsync(default));
        await store.ClearAsync(default);
        Assert.Null(await store.LoadAsync(default));
        Assert.Null(await new MemoryDesktopActivationStore().LoadAsync(default));
    }
}
#endif
