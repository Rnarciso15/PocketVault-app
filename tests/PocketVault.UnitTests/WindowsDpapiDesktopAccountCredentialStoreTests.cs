// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Infrastructure.Accounts;
using PocketVault.Application.Accounts;

namespace PocketVault.UnitTests;

public sealed class WindowsDpapiDesktopAccountCredentialStoreTests
{
    [Fact]
    public async Task Credential_is_protected_on_disk_and_device_identity_survives_clear()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "account.bin");
        var store = new WindowsDpapiDesktopAccountCredentialStore(path);
        var token = new string('A', 43);

        try
        {
            var deviceId = await store.GetOrCreateDeviceIdAsync(CancellationToken.None);
            await store.SaveAsync(new(deviceId, token, DateTimeOffset.Parse("2026-12-01T00:00:00Z")), CancellationToken.None);

            Assert.DoesNotContain(token, await File.ReadAllTextAsync(path));
            Assert.Equal(new DesktopAccountCredential(deviceId, token, DateTimeOffset.Parse("2026-12-01T00:00:00Z")),
                await store.LoadAsync(CancellationToken.None));

            await store.ClearCredentialAsync(CancellationToken.None);

            Assert.Null(await store.LoadAsync(CancellationToken.None));
            Assert.Equal(deviceId, await store.GetOrCreateDeviceIdAsync(CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory)) TestDirectory.Delete(directory);
        }
    }
}
