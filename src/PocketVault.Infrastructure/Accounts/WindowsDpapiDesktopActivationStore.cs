// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Application.Accounts;
using PocketVault.Core.Persistence;

namespace PocketVault.Infrastructure.Accounts;

/// <summary>
/// Guarda a prova de ativação (só identificadores e datas) em <c>config/desktop-activation.bin</c>, sob
/// <see cref="AppDataVaultPaths"/>, protegida por DPAPI do utilizador atual como a credencial da conta. Sem Registry
/// e sem criptografia própria. Não protege o cofre: não o cifra nem deriva chaves dele.
/// </summary>
public sealed class WindowsDpapiDesktopActivationStore : IDesktopActivationStore
{
    private static readonly byte[] Entropy = "PocketVault/DesktopActivation/v1"u8.ToArray();
    private readonly string _path;
    private readonly Uri? _issuerOrigin;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WindowsDpapiDesktopActivationStore() : this(AppDataVaultPaths.ResolveUnderRoot("config", "desktop-activation.bin")) { }

    public WindowsDpapiDesktopActivationStore(Uri issuerOrigin)
        : this(AppDataVaultPaths.ResolveUnderRoot("config", "desktop-activation.bin"), issuerOrigin) { }

    internal WindowsDpapiDesktopActivationStore(string path, Uri? issuerOrigin = null)
    {
        _path = Path.GetFullPath(path);
        _issuerOrigin = issuerOrigin;
    }

    /// <summary>Um ficheiro ilegível, de outro utilizador do Windows ou adulterado vale como «sem ativação».</summary>
    public async Task<DesktopActivationRecord?> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!OperatingSystem.IsWindows() || !File.Exists(_path)) return null;
            byte[] protectedValue;
            try { protectedValue = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
            byte[]? clearValue = null;
            try
            {
                clearValue = ProtectedData.Unprotect(protectedValue, Entropy, DataProtectionScope.CurrentUser);
                var record = JsonSerializer.Deserialize<DesktopActivationRecord>(clearValue);
                return record is null || record.AccountId == Guid.Empty || record.DeviceId == Guid.Empty
                    || record.LastValidatedUtc < record.ActivatedUtc
                    || (_issuerOrigin is not null && record.IssuerOrigin != _issuerOrigin) ? null : record;
            }
            catch (CryptographicException) { return null; }
            catch (JsonException) { return null; }
            finally
            {
                CryptographicOperations.ZeroMemory(protectedValue);
                if (clearValue is not null) CryptographicOperations.ZeroMemory(clearValue);
            }
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(DesktopActivationRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.AccountId == Guid.Empty || record.DeviceId == Guid.Empty || record.LastValidatedUtc < record.ActivatedUtc)
            throw new ArgumentException("The activation record is invalid.", nameof(record));
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Desktop activation is only available on Windows.");
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        byte[]? clearValue = null, protectedValue = null;
        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            clearValue = JsonSerializer.SerializeToUtf8Bytes(record with { IssuerOrigin = _issuerOrigin ?? record.IssuerOrigin });
            protectedValue = ProtectedData.Protect(clearValue, Entropy, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            await File.WriteAllBytesAsync(temporary, protectedValue, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (clearValue is not null) CryptographicOperations.ZeroMemory(clearValue);
            if (protectedValue is not null) CryptographicOperations.ZeroMemory(protectedValue);
            if (File.Exists(temporary)) File.Delete(temporary);
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { if (File.Exists(_path)) File.Delete(_path); }
        finally { _gate.Release(); }
    }
}
