// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace PocketVault.Web.Application.Feedback;

public sealed record FeedbackTokenReading(Guid Nonce, DateTimeOffset IssuedUtc)
{
    /// <summary>Hash do identificador de uso único: é isto, e nunca o valor em claro, que a base guarda para a idempotência.</summary>
    public byte[] KeyHash() => SHA256.HashData(Nonce.ToByteArray());

    /// <summary>
    /// Chave de idempotência do encaminhamento, derivada de <c>submission_key_hash</c> (com separação de domínio): um reenvio do
    /// mesmo envio dá a mesma chave e o outbox nunca enfileira uma segunda cópia. Não revela o identificador do envio.
    /// </summary>
    public Guid ForwardKey()
    {
        var domain = "pocketvault.feedback.forward.v1"u8;
        var hash = KeyHash();
        var input = new byte[domain.Length + hash.Length];
        domain.CopyTo(input); hash.CopyTo(input, domain.Length);
        return new Guid(SHA256.HashData(input).AsSpan(0, 16));
    }
}

/// <summary>
/// Token de envio (ADR-0098): emitido quando o formulário abre, autenticado e cifrado pelo Data Protection do servidor, com um
/// identificador aleatório e a hora de emissão. Serve de idempotência (o mesmo token nunca cria duas linhas) e de tempo mínimo
/// medido pelo servidor (o relógio do cliente não conta). Não contém dados do utilizador.
/// </summary>
public interface IFeedbackSubmissionTokens
{
    string Issue();
    FeedbackTokenReading? Read(string? token);
}

public sealed class FeedbackSubmissionTokens(IDataProtectionProvider protection, TimeProvider clock) : IFeedbackSubmissionTokens
{
    private readonly IDataProtector _protector = protection.CreateProtector("PocketVault.Web/FeedbackSubmission/v1");

    public string Issue() => _protector.Protect(
        Guid.NewGuid().ToString("N") + "." + clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

    public FeedbackTokenReading? Read(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 512) return null;
        try
        {
            var parts = _protector.Unprotect(token).Split('.');
            if (parts.Length != 2 || !Guid.TryParseExact(parts[0], "N", out var nonce)
                || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return null;
            return new(nonce, DateTimeOffset.FromUnixTimeSeconds(seconds));
        }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }
}
