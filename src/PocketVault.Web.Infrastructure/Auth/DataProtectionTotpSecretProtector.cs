// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>Protege novos segredos TOTP com o key ring ASP.NET Core persistido pelo host IIS.</summary>
public sealed class DataProtectionTotpSecretProtector : ITotpSecretProtector
{
    public const string VersionMarker = "PVTOTP2:";
    private static readonly byte[] Marker = Encoding.ASCII.GetBytes(VersionMarker);
    private readonly IDataProtector _protector;
    private readonly IAdminTotpSecretProtector _legacy;

    public DataProtectionTotpSecretProtector(IDataProtectionProvider provider, IAdminTotpSecretProtector legacy)
    {
        _protector = (provider ?? throw new ArgumentNullException(nameof(provider)))
            .CreateProtector("PocketVault.Web", "AccountTotp", "v2");
        _legacy = legacy ?? throw new ArgumentNullException(nameof(legacy));
    }

    public byte[] Protect(ReadOnlySpan<byte> secret)
    {
        if (secret.IsEmpty) throw new ArgumentException("TOTP secret is required.", nameof(secret));
        var plaintext = secret.ToArray();
        try
        {
            var protectedPayload = _protector.Protect(plaintext);
            var result = new byte[Marker.Length + protectedPayload.Length];
            Marker.CopyTo(result, 0);
            protectedPayload.CopyTo(result, Marker.Length);
            CryptographicOperations.ZeroMemory(protectedPayload);
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public byte[]? Unprotect(byte[] protectedSecret)
    {
        if (protectedSecret is not { Length: > 0 }) return null;
        if (!protectedSecret.AsSpan().StartsWith(Marker)) return _legacy.Unprotect(protectedSecret);
        var payload = protectedSecret.AsSpan(Marker.Length).ToArray();
        try { return _protector.Unprotect(payload); }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }
}
