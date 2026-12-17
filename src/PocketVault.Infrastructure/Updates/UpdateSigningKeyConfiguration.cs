// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Infrastructure.Updates;

/// <summary>Chaves de distribuição compiladas no cliente; vazia até à aprovação da chave de produção.</summary>
public static class UpdateSigningKeyConfiguration
{
    public const string PinnedPublicKeyBase64 = "";
    public const string PinnedKeyId = "";

    public static UpdateSigningKeyRing CreateKeyRing()
    {
        return TryCreateKeyRing(PinnedPublicKeyBase64, PinnedKeyId, out var keyRing) ? keyRing : new([]);
    }

    public static bool TryCreateKeyRing(string publicKeyBase64, string keyId, out UpdateSigningKeyRing keyRing)
    {
        keyRing = new([]);
        if (string.IsNullOrEmpty(publicKeyBase64) && string.IsNullOrEmpty(keyId)) return true;
        if (string.IsNullOrEmpty(publicKeyBase64) || string.IsNullOrEmpty(keyId)) return false;
        try
        {
            var publicKey = Convert.FromBase64String(publicKeyBase64);
            var computedKeyId = Convert.ToHexString(SHA256.HashData(publicKey)[..16]).ToLowerInvariant();
            if (!string.Equals(keyId, computedKeyId, StringComparison.Ordinal)) return false;
            keyRing = new([new UpdateSigningPublicKey(keyId, publicKey)]);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or CryptographicException)
        {
            return false;
        }
    }

    public static bool MatchesPinnedKey(ReadOnlySpan<byte> candidate)
    {
        if (!TryCreateKeyRing(PinnedPublicKeyBase64, PinnedKeyId, out var ring) || !ring.HasTrustedKeys) return false;
        return CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(PinnedPublicKeyBase64), candidate);
    }
}
