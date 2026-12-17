// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Web.Infrastructure.SqlServer;

internal static class SqlServerSessionTokenHash
{
    public static byte[]? TryHash(string? token)
    {
        if (token is not { Length: 43 } || token.Any(character =>
                character is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            return null;
        byte[] raw;
        try { raw = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "="); }
        catch (FormatException) { return null; }
        try { return raw.Length == 32 ? SHA256.HashData(raw) : null; }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }
}
