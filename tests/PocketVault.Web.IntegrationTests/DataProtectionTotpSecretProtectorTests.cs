// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using PocketVault.Web.Infrastructure.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class DataProtectionTotpSecretProtectorTests : IDisposable
{
    private readonly string _keyDirectory = Path.Combine(Path.GetTempPath(), "PocketVaultTotpProtector-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void NewTotpSecretsUseVersionedDataProtectionPayloads()
    {
        var provider = DataProtectionProvider.Create(new DirectoryInfo(_keyDirectory));
        var protector = new DataProtectionTotpSecretProtector(provider, new DpapiTotpSecretProtector());
        var secret = Enumerable.Range(1, 20).Select(value => (byte)value).ToArray();

        var encrypted = protector.Protect(secret);

        Assert.StartsWith(DataProtectionTotpSecretProtector.VersionMarker, System.Text.Encoding.ASCII.GetString(encrypted));
        var restartedProvider = DataProtectionProvider.Create(new DirectoryInfo(_keyDirectory));
        var restartedProtector = new DataProtectionTotpSecretProtector(restartedProvider, new DpapiTotpSecretProtector());
        var clear = restartedProtector.Unprotect(encrypted);
        Assert.NotNull(clear);
        Assert.Equal(secret, clear!);
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(clear!);
    }

    [Fact]
    public void ExistingDpapiTotpSecretsRemainReadableDuringMigration()
    {
        if (!OperatingSystem.IsWindows()) return;
        var provider = DataProtectionProvider.Create(new DirectoryInfo(_keyDirectory));
        var legacy = new DpapiTotpSecretProtector();
        var protector = new DataProtectionTotpSecretProtector(provider, legacy);
        var secret = Enumerable.Range(1, 20).Select(value => (byte)value).ToArray();
        var oldCiphertext = legacy.Protect(secret);

        var clear = protector.Unprotect(oldCiphertext);

        Assert.Equal(secret, clear);
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(clear!);
    }

    public void Dispose()
    {
        if (Directory.Exists(_keyDirectory)) Directory.Delete(_keyDirectory, recursive: true);
    }
}
