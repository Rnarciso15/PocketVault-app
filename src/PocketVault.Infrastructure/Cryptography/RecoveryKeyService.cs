// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Vaults;

namespace PocketVault.Infrastructure.Cryptography;

public sealed class RecoveryKeyService : IRecoveryKeyService
{
    private static ReadOnlySpan<byte> CheckInfo => "PocketVault/RecoveryKeyCheck/v1"u8;

    public byte[] Generate() => RandomNumberGenerator.GetBytes(32);

    public byte[] DeriveKey(ReadOnlySpan<byte> recoveryKey, ReadOnlySpan<byte> salt, Guid vaultId)
    {
        if (recoveryKey.Length != 32) throw new ArgumentException("The recovery key must contain exactly 256 bits.", nameof(recoveryKey));
        if (salt.Length != 16) throw new ArgumentException("The recovery salt must contain exactly 128 bits.", nameof(salt));
        Span<byte> vaultBytes = stackalloc byte[16];
        vaultId.TryWriteBytes(vaultBytes, bigEndian: true, out _);
        byte[]? info = null;
        byte[]? saltCopy = null;
        byte[]? recoveryKeyCopy = null;
        byte[]? prk = null;
        byte[]? input = null;
        byte[]? expanded = null;
        try
        {
            info = new byte[CheckInfo.Length + vaultBytes.Length];
            CheckInfo.CopyTo(info);
            vaultBytes.CopyTo(info.AsSpan(CheckInfo.Length));
            saltCopy = salt.ToArray();
            recoveryKeyCopy = recoveryKey.ToArray();
            using var hmac = new HMACSHA256(saltCopy);
            prk = hmac.ComputeHash(recoveryKeyCopy);
            using var expand = new HMACSHA256(prk);
            input = new byte[info.Length + 1];
            info.CopyTo(input);
            input[^1] = 1;
            expanded = expand.ComputeHash(input);
            return expanded[..32];
        }
        finally
        {
            if (info is not null) CryptographicOperations.ZeroMemory(info);
            if (saltCopy is not null) CryptographicOperations.ZeroMemory(saltCopy);
            if (recoveryKeyCopy is not null) CryptographicOperations.ZeroMemory(recoveryKeyCopy);
            if (prk is not null) CryptographicOperations.ZeroMemory(prk);
            if (input is not null) CryptographicOperations.ZeroMemory(input);
            if (expanded is not null) CryptographicOperations.ZeroMemory(expanded);
        }
    }

    public string Format(ReadOnlySpan<byte> recoveryKey)
    {
        if (recoveryKey.Length != 32) throw new ArgumentException("The recovery key must contain exactly 256 bits.", nameof(recoveryKey));
        var encoded = Base32Encode(recoveryKey);
        return string.Join('-', Enumerable.Range(0, (encoded.Length + 3) / 4).Select(i => encoded.Substring(i * 4, Math.Min(4, encoded.Length - i * 4))));
    }

    private static string Base32Encode(ReadOnlySpan<byte> value)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var result = new StringBuilder((value.Length * 8 + 4) / 5);
        var buffer = 0;
        var bits = 0;
        foreach (var current in value)
        {
            buffer = (buffer << 8) | current;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                result.Append(alphabet[(buffer >> bits) & 31]);
            }
        }
        if (bits > 0) result.Append(alphabet[(buffer << (5 - bits)) & 31]);
        return result.ToString();
    }
}
