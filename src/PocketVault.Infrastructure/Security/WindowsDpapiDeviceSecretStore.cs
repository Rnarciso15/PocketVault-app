// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Persistence;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Security;

public sealed class WindowsDpapiDeviceSecretStore : IProtectedDeviceSecretStore
{
    private static readonly byte[] EntropyPrefix = "PocketVault/DeviceSecret/v1"u8.ToArray();
    private readonly string _directory;
    private readonly string _localIdentity;

    public WindowsDpapiDeviceSecretStore(string? directory = null, string? localIdentity = null)
    {
        _directory = directory ?? AppDataVaultPaths.ResolveUnderRoot("device-secrets");
        _localIdentity = string.IsNullOrWhiteSpace(localIdentity) ? Environment.UserName : localIdentity;
        if (string.IsNullOrWhiteSpace(_localIdentity)) throw new ArgumentException("A stable local identity is required.", nameof(localIdentity));
    }

    public async Task<byte[]> GetOrCreateAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI is only available on Windows.");
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_directory);
        var path = GetPath(vaultId);
        if (File.Exists(path))
        {
            var protectedValue = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            try { return ProtectedData.Unprotect(protectedValue, Entropy(vaultId), DataProtectionScope.CurrentUser); }
            catch (CryptographicException) { throw new VaultAuthenticationException(); }
            finally { CryptographicOperations.ZeroMemory(protectedValue); }
        }

        var secret = RandomNumberGenerator.GetBytes(32);
        byte[]? protectedSecret = null;
        var secretTransferred = false;
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            protectedSecret = ProtectedData.Protect(secret, Entropy(vaultId), DataProtectionScope.CurrentUser);
            await File.WriteAllBytesAsync(temporary, protectedSecret, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: false);
            secretTransferred = true;
            return secret;
        }
        catch (IOException) when (File.Exists(path))
        {
            CryptographicOperations.ZeroMemory(secret);
            var existing = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            try { return ProtectedData.Unprotect(existing, Entropy(vaultId), DataProtectionScope.CurrentUser); }
            finally { CryptographicOperations.ZeroMemory(existing); }
        }
        finally
        {
            if (!secretTransferred) CryptographicOperations.ZeroMemory(secret);
            if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public Task DeleteAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetPath(vaultId);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    private string GetPath(Guid vaultId) => Path.Combine(_directory, $"{vaultId:N}.bin");

    private byte[] Entropy(Guid vaultId)
    {
        var identity = Encoding.UTF8.GetBytes(_localIdentity);
        var result = new byte[EntropyPrefix.Length + 16 + identity.Length];
        EntropyPrefix.CopyTo(result, 0);
        vaultId.TryWriteBytes(result.AsSpan(EntropyPrefix.Length), bigEndian: true, out _);
        identity.CopyTo(result, EntropyPrefix.Length + 16);
        CryptographicOperations.ZeroMemory(identity);
        return result;
    }
}
