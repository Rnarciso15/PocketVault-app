// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Infrastructure.Security;

namespace PocketVault.UnitTests;

public sealed class WindowsDpapiDeviceSecretStoreTests
{
    [Fact]
    public async Task Device_secret_is_protected_stable_and_removable()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-device-secret-test-" + Guid.NewGuid().ToString("N"));
        byte[]? first = null;
        byte[]? second = null;
        byte[]? protectedBytes = null;
        try
        {
            var store = new WindowsDpapiDeviceSecretStore(directory, "synthetic-test-device");
            var vaultId = Guid.NewGuid();
            first = await store.GetOrCreateAsync(vaultId);
            var path = Assert.Single(Directory.GetFiles(directory));
            protectedBytes = await File.ReadAllBytesAsync(path);

            Assert.Equal(32, first.Length);
            Assert.NotEqual(32, protectedBytes.Length);
            Assert.False(first.AsSpan().SequenceEqual(protectedBytes));

            second = await store.GetOrCreateAsync(vaultId);
            Assert.Equal(first, second);

            await store.DeleteAsync(vaultId);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (first is not null) CryptographicOperations.ZeroMemory(first);
            if (second is not null) CryptographicOperations.ZeroMemory(second);
            if (protectedBytes is not null) CryptographicOperations.ZeroMemory(protectedBytes);
            if (Directory.Exists(directory)) TestDirectory.Delete(directory);
        }
    }
}
