// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.Versioning;
using System.Security.Cryptography;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>
/// Protects the local administrative operator's TOTP secret and reads legacy account TOTP values
/// during migration. Account secrets created by the current Web flow use ASP.NET Core Data
/// Protection. DPAPI LocalMachine ties this legacy payload to the machine and does not protect
/// against someone who controls it.
/// </summary>
public sealed class DpapiTotpSecretProtector : IAdminTotpSecretProtector
{
    private static readonly byte[] Entropy = "PocketVault/WebTotpSecret/v1"u8.ToArray();

    public byte[] Protect(ReadOnlySpan<byte> secret)
    {
        if (!OperatingSystem.IsWindows() || secret.IsEmpty) throw new InvalidOperationException("TOTP secrets are unavailable.");
        return ProtectCore(secret);
    }

    /// <summary>Returns the secret, or null when it cannot be opened here. Never throws the reason.</summary>
    public byte[]? Unprotect(byte[] protectedSecret)
    {
        if (!OperatingSystem.IsWindows() || protectedSecret is not { Length: > 0 }) return null;
        try { return UnprotectCore(protectedSecret); }
        catch (CryptographicException) { return null; }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectCore(ReadOnlySpan<byte> secret) => ProtectedData.Protect(secret.ToArray(), Entropy, DataProtectionScope.LocalMachine);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectCore(byte[] value) => ProtectedData.Unprotect(value, Entropy, DataProtectionScope.LocalMachine);
}
