// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Web.Application.ExternalLogin;

/// <summary>Estado de uma tentativa em curso, guardado num cookie cifrado de curta duração (nunca na base de dados).</summary>
public sealed record ExternalLoginTransaction(ExternalProvider Provider, ExternalLoginPurpose Purpose, Guid? AccountId,
    string State, string Nonce, string CodeVerifier, DateTimeOffset ExpiresUtc)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public static ExternalLoginTransaction Create(ExternalProvider provider, ExternalLoginPurpose purpose, Guid? accountId, DateTimeOffset now) =>
        new(provider, purpose, accountId, Random(), Random(), Random(48), now + Lifetime);

    /// <summary>PKCE S256 (RFC 7636): <c>BASE64URL(SHA256(verifier))</c>.</summary>
    public string CodeChallenge => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(CodeVerifier)));

    public bool StateMatches(string? candidate) => candidate is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(State));

    private static string Random(int bytes = 32) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
