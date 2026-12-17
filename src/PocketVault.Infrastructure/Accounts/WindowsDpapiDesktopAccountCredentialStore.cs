// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Application.Accounts;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Accounts;

public sealed class WindowsDpapiDesktopAccountCredentialStore : IDesktopAccountCredentialStore
{
    private static readonly byte[] Entropy = "PocketVault/DesktopAccountCredential/v1"u8.ToArray();
    private readonly string _path;
    private readonly Uri? _issuerOrigin;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WindowsDpapiDesktopAccountCredentialStore() : this(AppDataVaultPaths.ResolveUnderRoot("config", "desktop-account.bin")) { }

    public WindowsDpapiDesktopAccountCredentialStore(Uri issuerOrigin)
        : this(AppDataVaultPaths.ResolveUnderRoot("config", "desktop-account.bin"), issuerOrigin) { }

    internal WindowsDpapiDesktopAccountCredentialStore(string path, Uri? issuerOrigin = null)
    {
        _path = Path.GetFullPath(path);
        _issuerOrigin = issuerOrigin;
    }

    public async Task<Guid> GetOrCreateDeviceIdAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
            if (state.DeviceId != Guid.Empty) return state.DeviceId;
            state = state with { DeviceId = Guid.NewGuid() };
            await WriteStateAsync(state, cancellationToken).ConfigureAwait(false);
            return state.DeviceId;
        }
        finally { _gate.Release(); }
    }

    public async Task<DesktopAccountCredential?> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
            return state.AccessToken is null || state.ExpiresUtc is null || (_issuerOrigin is not null && state.IssuerOrigin != _issuerOrigin)
                ? null
                : new DesktopAccountCredential(state.DeviceId, state.AccessToken, state.ExpiresUtc.Value, state.IssuerOrigin);
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        if (credential.DeviceId == Guid.Empty || !IsToken(credential.AccessToken)
            || (_issuerOrigin is not null && credential.IssuerOrigin != _issuerOrigin))
            throw new ArgumentException("The account credential is invalid.", nameof(credential));
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await WriteStateAsync(new(credential.DeviceId, credential.AccessToken, credential.ExpiresUtc, credential.IssuerOrigin), cancellationToken).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    public async Task ClearCredentialAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path)) return;
            var state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
            await WriteStateAsync(state with { AccessToken = null, ExpiresUtc = null, IssuerOrigin = null }, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<CredentialState> ReadStateAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Desktop account credentials are only available on Windows.");
        if (!File.Exists(_path)) return new(Guid.Empty, null, null);
        var protectedValue = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false);
        byte[]? clearValue = null;
        try
        {
            clearValue = ProtectedData.Unprotect(protectedValue, Entropy, DataProtectionScope.CurrentUser);
            var state = JsonSerializer.Deserialize<CredentialState>(clearValue);
            if (state is null || state.DeviceId == Guid.Empty
                || (state.AccessToken is null) != (state.ExpiresUtc is null)
                || (state.AccessToken is not null && !IsToken(state.AccessToken)))
                throw new IOException("The saved account credential is invalid.");
            return state;
        }
        catch (CryptographicException) { throw new IOException("The saved account credential cannot be opened for this Windows user."); }
        catch (JsonException) { throw new IOException("The saved account credential is invalid."); }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedValue);
            if (clearValue is not null) CryptographicOperations.ZeroMemory(clearValue);
        }
    }

    private async Task WriteStateAsync(CredentialState state, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Desktop account credentials are only available on Windows.");
        if (state.DeviceId == Guid.Empty || (state.AccessToken is null) != (state.ExpiresUtc is null)
            || (state.AccessToken is not null && !IsToken(state.AccessToken)))
            throw new ArgumentException("The account credential state is invalid.", nameof(state));
        var clearValue = JsonSerializer.SerializeToUtf8Bytes(state);
        var protectedValue = ProtectedData.Protect(clearValue, Entropy, DataProtectionScope.CurrentUser);
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, protectedValue, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearValue);
            CryptographicOperations.ZeroMemory(protectedValue);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static bool IsToken(string token) => token.Length == 43
        && token.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    private sealed record CredentialState(Guid DeviceId, string? AccessToken, DateTimeOffset? ExpiresUtc, Uri? IssuerOrigin = null);
}
