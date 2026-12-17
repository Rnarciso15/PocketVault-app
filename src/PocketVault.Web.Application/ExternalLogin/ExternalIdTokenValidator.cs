// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PocketVault.Web.Application.ExternalLogin;

/// <summary>
/// Valida as alegações de um <c>id_token</c> recebido diretamente do endpoint de tokens por TLS (OIDC Core 3.1.3.7: nesse caso a
/// validação TLS do servidor substitui a verificação da assinatura). Verifica emissor, audiência, expiração, <c>nonce</c> e
/// <c>sub</c>. Não faz criptografia nem rede; nunca aceita um token que não venha da troca do código feita por nós.
/// </summary>
public static class ExternalIdTokenValidator
{
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    public static string? ValidateAndGetSubject(string? idToken, IReadOnlyCollection<string> issuers, string audience, string expectedNonce, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(idToken) || idToken.Length > 8192 || string.IsNullOrEmpty(audience) || string.IsNullOrEmpty(expectedNonce)) return null;
        var parts = idToken.Split('.');
        if (parts.Length != 3 || parts[1].Length == 0) return null;
        try
        {
            using var document = JsonDocument.Parse(Base64UrlDecode(parts[1]));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var issuer = Text(root, "iss");
            if (issuer is null || !issuers.Contains(issuer, StringComparer.Ordinal)) return null;
            if (!Audience(root, audience)) return null;
            if (!root.TryGetProperty("exp", out var exp) || exp.ValueKind != JsonValueKind.Number || !exp.TryGetInt64(out var expSeconds)) return null;
            if (DateTimeOffset.FromUnixTimeSeconds(expSeconds) + ClockSkew <= now) return null;
            if (root.TryGetProperty("iat", out var iat) && iat.ValueKind == JsonValueKind.Number && iat.TryGetInt64(out var iatSeconds)
                && DateTimeOffset.FromUnixTimeSeconds(iatSeconds) - ClockSkew > now) return null;
            var nonce = Text(root, "nonce");
            if (nonce is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(nonce), Encoding.UTF8.GetBytes(expectedNonce))) return null;
            var subject = Text(root, "sub");
            return subject is { Length: > 0 and <= 255 } ? subject : null;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Audience(JsonElement root, string audience)
    {
        if (!root.TryGetProperty("aud", out var aud)) return false;
        return aud.ValueKind switch
        {
            JsonValueKind.String => string.Equals(aud.GetString(), audience, StringComparison.Ordinal),
            // Várias audiências exigiriam também `azp`; aceitamos só quando a lista é exatamente a nossa.
            JsonValueKind.Array => aud.GetArrayLength() == 1 && aud[0].ValueKind == JsonValueKind.String
                && string.Equals(aud[0].GetString(), audience, StringComparison.Ordinal),
            _ => false
        };
    }

    internal static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return Convert.FromBase64String(padded);
    }
}
