// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace PocketVault.Web.Application.Feedback;

/// <summary>
/// Configuração do formulário de feedback (ADR-0098). Secção <c>PocketVault:Feedback</c>, isto é, variáveis
/// <c>PocketVault__Feedback__...</c>. O remetente autenticado é o já existente <c>PocketVault:Email:From</c> (e
/// <c>PocketVault__Email__Username</c>); aqui só se configura o destino fixo do encaminhamento. Nada é inventado por omissão:
/// sem destinatário, o encaminhamento está desligado e o feedback fica apenas na base (visível na administração).
/// </summary>
public sealed class FeedbackOptions
{
    public const string SectionName = "PocketVault:Feedback";

    /// <summary>Destino fixo do encaminhamento (por exemplo a caixa de suporte). Nunca vem do utilizador.</summary>
    public string? SupportRecipient { get; set; }
    /// <summary>Liga o encaminhamento por email via outbox persistente. Exige <c>PocketVault:Email:DeliveryEnabled</c>.</summary>
    public bool ForwardingEnabled { get; set; }
    /// <summary>Tempo mínimo entre abrir o formulário (emissão do token) e enviá-lo; abaixo disso é tratado como automatizado.</summary>
    public int MinimumFillSeconds { get; set; } = 3;
    public int TokenLifetimeMinutes { get; set; } = 120;
    public FeedbackInvitationOptions Invitations { get; set; } = new();
}

public sealed class FeedbackInvitationOptions
{
    /// <summary>Desligado por omissão: o convite só corre com configuração explícita.</summary>
    public bool Enabled { get; set; }
    public int DelayDays { get; set; } = 7;
    /// <summary>Só contas cuja verificação do email é igual ou posterior a esta data são elegíveis (nunca o histórico anterior).</summary>
    public DateTimeOffset? EligibleSince { get; set; }
    /// <summary>Janela máxima: uma conta verificada há mais tempo do que isto nunca recebe o convite.</summary>
    public int MaxAgeDays { get; set; } = 60;
    public int BatchSize { get; set; } = 20;
    public int ScanIntervalMinutes { get; set; } = 10;
}

public sealed class FeedbackOptionsValidator(IConfiguration configuration) : IValidateOptions<FeedbackOptions>
{
    public ValidateOptionsResult Validate(string? name, FeedbackOptions options)
    {
        var errors = new List<string>();
        if (options.MinimumFillSeconds is < 0 or > 30) errors.Add("PocketVault:Feedback:MinimumFillSeconds must be between 0 and 30.");
        if (options.TokenLifetimeMinutes is < 5 or > 1440) errors.Add("PocketVault:Feedback:TokenLifetimeMinutes must be between 5 and 1440.");
        var delivery = configuration.GetValue<bool>("PocketVault:Email:DeliveryEnabled");
        if (options.ForwardingEnabled)
        {
            if (!FeedbackAddress.IsSafeMailbox(options.SupportRecipient)) errors.Add("PocketVault:Feedback:SupportRecipient must be one plain mailbox when forwarding is enabled.");
            if (!delivery) errors.Add("Feedback forwarding requires PocketVault:Email:DeliveryEnabled.");
        }
        var invitations = options.Invitations;
        if (invitations.Enabled)
        {
            if (invitations.DelayDays is < 1 or > 30) errors.Add("PocketVault:Feedback:Invitations:DelayDays must be between 1 and 30.");
            if (invitations.MaxAgeDays <= invitations.DelayDays || invitations.MaxAgeDays > 365) errors.Add("PocketVault:Feedback:Invitations:MaxAgeDays must be greater than DelayDays and at most 365.");
            if (invitations.EligibleSince is null) errors.Add("PocketVault:Feedback:Invitations:EligibleSince is required when invitations are enabled.");
            if (invitations.BatchSize is < 1 or > 100) errors.Add("PocketVault:Feedback:Invitations:BatchSize must be between 1 and 100.");
            if (invitations.ScanIntervalMinutes is < 1 or > 1440) errors.Add("PocketVault:Feedback:Invitations:ScanIntervalMinutes must be between 1 and 1440.");
            if (!delivery) errors.Add("Feedback invitations require PocketVault:Email:DeliveryEnabled.");
            if (!FeedbackAddress.TryReadHttpsOrigin(configuration["PocketVault:Email:PublicOrigin"] ?? "https://pocketvault.pt", out _))
                errors.Add("PocketVault:Email:PublicOrigin must be an HTTPS origin when invitations are enabled.");
        }
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Validações de endereço e de origem partilhadas pelo formulário e pelos modelos de email.</summary>
public static class FeedbackAddress
{
    private const string Forbidden = "<>(),;:\"\\[] ";

    /// <summary>
    /// Uma única caixa simples: sem nome de apresentação, sem listas, sem controlo nem espaço (impede cabeçalhos injetados por CR/LF),
    /// com domínio que contém um ponto. É esta a única forma aceite em <c>Reply-To</c> e em destinos configurados.
    /// </summary>
    public static bool IsSafeMailbox(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 254 || value != value.Trim()) return false;
        if (value.Any(char.IsControl) || value.Any(c => Forbidden.Contains(c) || c > 126)) return false;
        var at = value.IndexOf('@');
        if (at < 1 || at != value.LastIndexOf('@') || at == value.Length - 1) return false;
        var domain = value[(at + 1)..];
        if (!domain.Contains('.') || domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains("..")) return false;
        return MailAddress.TryCreate(value, out var address) && string.Equals(address.Address, value, StringComparison.Ordinal);
    }

    public static bool TryReadHttpsOrigin(string? value, out string origin)
    {
        origin = "";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/" || string.IsNullOrEmpty(uri.Host))
            return false;
        origin = uri.GetLeftPart(UriPartial.Authority);
        return true;
    }
}
