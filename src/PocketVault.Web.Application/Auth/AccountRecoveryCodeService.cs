// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Web.Application.Auth;

/// <summary>Emite códigos de recuperação de uso único; o armazenamento recebe apenas SHA-256.</summary>
public sealed class AccountRecoveryCodeService(IAccountRecoveryCodeStore store)
{
    public const int CodeCount = 8;
    private const int CodeBytes = 32;

    public async Task<IReadOnlyList<string>> IssueAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) throw new ArgumentException("An account is required.", nameof(accountId));
        var codes = new List<string>(CodeCount);
        var hashes = new List<byte[]>(CodeCount);
        try
        {
            for (var index = 0; index < CodeCount; index++)
            {
                var raw = RandomNumberGenerator.GetBytes(CodeBytes);
                try
                {
                    codes.Add(Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
                    var codeBytes = Encoding.ASCII.GetBytes(codes[^1]);
                    try { hashes.Add(SHA256.HashData(codeBytes)); }
                    finally { CryptographicOperations.ZeroMemory(codeBytes); }
                }
                finally { CryptographicOperations.ZeroMemory(raw); }
            }
            await store.ReplaceRecoveryCodeHashesAsync(accountId, hashes, cancellationToken).ConfigureAwait(false);
            return codes.AsReadOnly();
        }
        finally
        {
            foreach (var hash in hashes) CryptographicOperations.ZeroMemory(hash);
        }
    }

    public Task<bool> ConsumeAsync(Guid accountId, string? code, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || !IsCanonical(code)) return Task.FromResult(false);
        return store.ConsumeRecoveryCodeAsync(accountId, code!, cancellationToken);
    }

    public Task<bool> RestoreRecentlyConsumedAsync(Guid accountId, string? code, DateTimeOffset consumedNotBefore, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || !IsCanonical(code)) return Task.FromResult(false);
        return store.RestoreRecentlyConsumedRecoveryCodeAsync(accountId, code!, consumedNotBefore, cancellationToken);
    }

    internal static bool TryHash(string? code, out byte[] hash)
    {
        hash = [];
        if (!IsCanonical(code)) return false;
        var bytes = Encoding.ASCII.GetBytes(code!);
        try { hash = SHA256.HashData(bytes); return true; }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static bool IsCanonical(string? code) => code is { Length: 43 }
        && code.All(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
}
