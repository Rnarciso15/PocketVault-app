// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Infrastructure.Email;

/// <summary>
/// Opções do email transacional (secção <c>PocketVault:Email</c>, variáveis <c>PocketVault__Email__*</c>).
/// Nenhum valor por omissão é um segredo ou um endereço real: o remetente, o utilizador, a password e o destinatário do
/// feedback têm de vir da configuração do host. <see cref="Validate"/> devolve só os NOMES das opções inválidas.
/// </summary>
public sealed class MonsterAspSmtpOptions
{
    public const string SectionName = "PocketVault:Email";
    public const string RequiredHost = "mail2516.mailasp.net";
    public const string RequiredPublicHost = "pocketvault.pt";

    /// <summary>Servidor SMTP autenticado (STARTTLS obrigatório; a validação do certificado nunca é desligada).</summary>
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string Username { get; set; } = "";
    /// <summary>Segredo. Nunca registado em logs nem em mensagens de erro.</summary>
    public string Password { get; set; } = "";
    /// <summary>Remetente autenticado; tem de coincidir com <see cref="Username"/>.</summary>
    public string From { get; set; } = "";
    /// <summary>Nome de apresentação do remetente (opcional, sem caracteres de controlo).</summary>
    public string? DisplayName { get; set; }
    public string? ReplyTo { get; set; }
    /// <summary>Destinatário das notificações de feedback/suporte (opcional; sem valor por omissão).</summary>
    public string? FeedbackRecipient { get; set; }
    /// <summary>Origem pública usada nos links dos emails (HTTPS, domínio oficial).</summary>
    public string PublicOrigin { get; set; } = "https://pocketvault.pt";
    public int TimeoutSeconds { get; set; } = 15;
    /// <summary>Liga a entrega real. Desligada, a fila acumula e nada é enviado.</summary>
    public bool DeliveryEnabled { get; set; }

    public bool IsValid() => Validate().Count == 0;

    /// <summary>Nomes das opções em falta ou inválidas (nunca os valores).</summary>
    public IReadOnlyList<string> Validate()
    {
        var invalid = new List<string>();
        if (!string.Equals(Host, RequiredHost, StringComparison.OrdinalIgnoreCase)) invalid.Add(nameof(Host));
        if (Port != 587) invalid.Add(nameof(Port));
        if (string.IsNullOrWhiteSpace(Username) || Username.Length > 320 || !IsMailbox(Username)) invalid.Add(nameof(Username));
        if (string.IsNullOrEmpty(Password) || Password.Length > 1024) invalid.Add(nameof(Password));
        if (!IsMailbox(From) || !string.Equals(Username, From, StringComparison.OrdinalIgnoreCase)) invalid.Add(nameof(From));
        if (!string.IsNullOrWhiteSpace(ReplyTo) && !IsMailbox(ReplyTo)) invalid.Add(nameof(ReplyTo));
        if (!string.IsNullOrWhiteSpace(FeedbackRecipient) && !IsMailbox(FeedbackRecipient)) invalid.Add(nameof(FeedbackRecipient));
        if (DisplayName is not null && !IsSafeDisplayName(DisplayName)) invalid.Add(nameof(DisplayName));
        if (!IsPublicOrigin(PublicOrigin)) invalid.Add(nameof(PublicOrigin));
        if (TimeoutSeconds is < 3 or > 60) invalid.Add(nameof(TimeoutSeconds));
        return invalid;
    }

    private static bool IsMailbox(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return false;
        try { return new System.Net.Mail.MailAddress(address).Address == address; }
        catch (FormatException) { return false; }
    }

    private static bool IsSafeDisplayName(string name) =>
        name.Length is >= 1 and <= 100 && !name.Any(char.IsControl) && name.IndexOfAny(['<', '>', '"', '@']) < 0;

    private static bool IsPublicOrigin(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, RequiredPublicHost, StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo) && uri.Query.Length == 0 && uri.Fragment.Length == 0
        && (uri.AbsolutePath == "/");
}
