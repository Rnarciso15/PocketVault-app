// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Infrastructure.Updates;

public sealed record UpdateSigningPublicKey(string KeyId, ReadOnlyMemory<byte> SubjectPublicKeyInfo);

/// <summary>Chaves públicas fixadas pela composição. O feed nunca pode acrescentar chaves de confiança.</summary>
public sealed class UpdateSigningKeyRing
{
    private readonly IReadOnlyDictionary<string, byte[]> _keys;

    public UpdateSigningKeyRing(IEnumerable<UpdateSigningPublicKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var validated = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (key is null || validated.Count >= 4 || !IsValidKeyId(key.KeyId)
                || key.SubjectPublicKeyInfo.Length is < 1 or > 128 || validated.ContainsKey(key.KeyId))
                throw new ArgumentException("A configuração de chaves de atualização é inválida.", nameof(keys));

            try
            {
                var bytes = key.SubjectPublicKeyInfo.ToArray();
                using var algorithm = ECDsa.Create();
                algorithm.ImportSubjectPublicKeyInfo(bytes, out var consumed);
                var parameters = algorithm.ExportParameters(false);
                if (consumed != bytes.Length || parameters.Curve.Oid.Value != "1.2.840.10045.3.1.7")
                    throw new ArgumentException("Só são aceites chaves públicas P-256.", nameof(keys));
                validated.Add(key.KeyId, algorithm.ExportSubjectPublicKeyInfo());
            }
            catch (CryptographicException)
            {
                throw new ArgumentException("A chave pública de atualização é inválida.", nameof(keys));
            }
        }
        _keys = validated;
    }

    public bool HasTrustedKeys => _keys.Count > 0;

    internal IEnumerable<KeyValuePair<string, byte[]>> Keys => _keys;

    private static bool IsValidKeyId(string? value) => value is { Length: > 0 and <= 64 }
        && char.IsAsciiLetterOrDigit(value[0])
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');
}
