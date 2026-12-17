// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.Json;

namespace PocketVault.Web.Application.Email;

/// <param name="ReplyTo">Opcional (ADR-0098): endereço simples validado, só em <c>Reply-To</c>; nunca remetente nem destinatário.</param>
public sealed record TransactionalEmail(string To, string Subject, string TextBody, string HtmlBody, bool IncludeBrandLogo = false, string? ReplyTo = null);

public sealed record AccountPasswordResetWorkItem(string EmailNormalized, EmailLanguage Language);

public sealed record EmailOutboxWorkItem(TransactionalEmail? Email, AccountPasswordResetWorkItem? PasswordResetRequest);

public interface IAccountPasswordResetRequestQueue
{
    Task EnqueueAsync(AccountPasswordResetWorkItem request, DateTimeOffset now, CancellationToken cancellationToken);
}

public interface IEmailSender
{
    Task SendAsync(TransactionalEmail message, CancellationToken cancellationToken);
}

public enum EmailDeliveryOutcome { Sent, Retryable, Permanent, Ambiguous }

public sealed class EmailDeliveryException(EmailDeliveryOutcome outcome) : Exception("Email delivery is unavailable.")
{
    public EmailDeliveryOutcome Outcome { get; } = outcome;
}

public enum EmailLanguage { PortuguesePortugal, English }

public static class EmailLanguages
{
    public const EmailLanguage Fallback = EmailLanguage.PortuguesePortugal;

    public static EmailLanguage FromLocale(string? locale) => locale?.Trim().ToLowerInvariant() switch
    {
        "en" or "en-gb" or "en-us" => EmailLanguage.English,
        _ => Fallback
    };
}

/// <summary>O que o aviso de segurança sugere: proteger a conta (ainda existe) ou responder à mensagem (já não existe).</summary>
public enum SecurityNoticeAdvice { ProtectAccount, ReplyToThisMessage }

public sealed record EmailTemplate(string Subject, string TextBody, string HtmlBody, bool IncludeBrandLogo = false);

public static class EmailTemplates
{
    public const string LogoContentId = "pocketvault-logo@pocketvault.pt";

    private static readonly DesignTokens Design = LoadDesign();
    private const string ParagraphStyle = "margin:0 0 16px;font-size:16px;line-height:1.55;";

    public static EmailTemplate AccountAction(string title, string greeting, string description, string actionUrl,
        string actionLabel, TimeSpan validity, string renewalInstructions, EmailLanguage language = EmailLanguage.PortuguesePortugal,
        string? validityDescription = null, string? heading = null, string? note = null)
    {
        if (validity <= TimeSpan.Zero || validity.TotalMinutes % 1 != 0) throw new ArgumentOutOfRangeException(nameof(validity));
        var validityText = validityDescription ?? (language == EmailLanguage.English
            ? $"This link is valid for {(int)validity.TotalMinutes} minutes."
            : $"Esta ligação é válida durante {(int)validity.TotalMinutes} minutos.");
        var safety = language == EmailLanguage.English
            ? "If you did not expect this message, you can ignore it."
            : "Se não esperavas esta mensagem, podes ignorá-la.";
        return Compose(title, heading ?? title, language, [greeting, .. description.Split("\n\n")],
            actionUrl, actionLabel, [.. new[] { note, validityText, renewalInstructions, safety }.OfType<string>()]);
    }

    public static EmailTemplate SecurityNotice(string title, string description,
        EmailLanguage language = EmailLanguage.PortuguesePortugal, SecurityNoticeAdvice advice = SecurityNoticeAdvice.ProtectAccount,
        string? heading = null)
    {
        var english = language == EmailLanguage.English;
        var deleted = advice == SecurityNoticeAdvice.ReplyToThisMessage;
        var guidance = english
            ? "Contact our support team straight away for help securing your account."
            : "Contacta de imediato a nossa equipa de suporte para te ajudar a proteger a tua conta.";
        return Compose(title, heading ?? title, language, [english ? "Hello," : "Olá,", .. description.Split("\n\n")],
            "https://pocketvault.pt/support", english ? (deleted ? "Contact support" : "Protect my account") : (deleted ? "Contactar o suporte" : "Proteger a minha conta"),
            noticeTitle: english ? "Do you recognise this change?" : "Não reconheces esta alteração?",
            notice: guidance, critical: deleted);
    }

    public static EmailTemplate Compose(string subject, string heading, EmailLanguage language, IReadOnlyList<string> paragraphs,
        string? actionUrl = null, string? actionLabel = null, IReadOnlyList<string>? afterAction = null,
        string? noticeTitle = null, string? notice = null, bool critical = false,
        string? secondaryUrl = null, string? secondaryLabel = null, string publicOrigin = "https://pocketvault.pt")
    {
        if (language is not (EmailLanguage.PortuguesePortugal or EmailLanguage.English)) throw new ArgumentOutOfRangeException(nameof(language));
        if (subject.Any(char.IsControl)) throw new ArgumentException("Email subject contains control characters.", nameof(subject));
        ValidateLink(actionUrl, actionLabel, publicOrigin);
        ValidateLink(secondaryUrl, secondaryLabel, publicOrigin);

        var text = new List<string> { heading };
        text.AddRange(paragraphs);
        var html = string.Concat(paragraphs.Select(Paragraph));
        if (notice is not null)
        {
            if (noticeTitle is not null) text.Add(noticeTitle);
            text.Add(notice);
            html += $"""<div class="{(critical ? "critical" : "notice")}" style="margin:0 0 20px;padding:14px 16px;border-radius:8px;background:{(critical ? "#fff0f1" : "#fff3d4")};color:{(critical ? "#7f1521" : "#543702")}"><strong>{Encode(noticeTitle)}</strong><br>{Encode(notice)}</div>""";
        }
        if (actionUrl is not null)
        {
            text.Add($"{actionLabel}: {actionUrl}");
            html += $"""<table role="presentation" cellspacing="0" cellpadding="0" style="margin:4px 0 24px"><tr><td bgcolor="{Design.Colors.Button}" style="border-radius:8px"><a href="{Encode(actionUrl)}" style="{Design.Inline.Button}">{Encode(actionLabel)}</a></td></tr></table>""";
        }
        if (afterAction is { Count: > 0 })
        {
            text.AddRange(afterAction);
            html += $"""<div class="info" style="background:#edf5ff;border-radius:8px;padding:16px 16px 1px;margin:0 0 20px">{string.Concat(afterAction.Select(Paragraph))}</div>""";
        }
        if (secondaryUrl is not null)
        {
            text.Add($"{secondaryLabel}: {secondaryUrl}");
            html += $"""<p style="{ParagraphStyle}"><a class="link" href="{Encode(secondaryUrl)}" style="color:#1258a6;text-decoration:underline">{Encode(secondaryLabel)}</a></p>""";
        }

        var english = language == EmailLanguage.English;
        var footer = english ? "The PocketVault team" : "Equipa PocketVault";
        text.Add(footer);
        var safeHeading = Encode(heading);
        var result = $$"""
            <!doctype html>
            <html lang="{{(english ? "en-GB" : "pt-PT")}}">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="color-scheme" content="light dark"><meta name="supported-color-schemes" content="light dark">
            <title>{{safeHeading}}</title>
            <style>
            :root { color-scheme: light dark; supported-color-schemes: light dark; }
            @media (max-width: 480px) { .content { padding: 22px !important; } }
            @media (prefers-color-scheme: dark) {
                .page { background: {{Design.Colors.Page}} !important; }
                .card { background: {{Design.Colors.Card}} !important; border-color: #454a53 !important; color: {{Design.Colors.TextPrimary}} !important; }
                .footer { border-color: #454a53 !important; color: #c3ccda !important; }
                .info { background: #24374e !important; }
                .notice { background: #4a3616 !important; color: #ffe4ab !important; }
                .critical { background: #501d25 !important; color: #ffd3d8 !important; }
                .link { color: #9bcaff !important; }
            }
            </style></head>
            <body class="page" bgcolor="#f1f3f6" style="margin:0;padding:0;background:#f1f3f6;font-family:{{Design.Font}}">
            <table class="page" role="presentation" width="100%" cellspacing="0" cellpadding="0" bgcolor="#f1f3f6" style="background:#f1f3f6"><tr><td align="center" style="padding:24px 12px">
            <!--[if mso]><table role="presentation" width="580" cellspacing="0" cellpadding="0"><tr><td><![endif]-->
            <table class="card" role="presentation" width="100%" cellspacing="0" cellpadding="0" bgcolor="#ffffff" style="max-width:580px;table-layout:fixed;background:#ffffff;color:#202936;border:1px solid #dfe5ec;border-radius:12px">
            <tr><td class="content" style="padding:32px;overflow-wrap:anywhere;word-break:break-word">
            <table role="presentation" cellspacing="0" cellpadding="0" style="margin-bottom:24px"><tr>
            <td style="padding-right:10px"><img src="cid:{{LogoContentId}}" alt="PocketVault" width="36" height="36" style="display:block;border:0"></td><td style="font-size:19px;font-weight:700">PocketVault</td>
            </tr></table>
            <h1 style="font-size:26px;line-height:1.2;margin:0 0 20px;font-weight:700">{{safeHeading}}</h1>
            {{html}}
            <p class="footer" style="padding-top:16px;border-top:1px solid #dfe5ec;margin:24px 0 0;color:#465367;font-size:14px;line-height:1.5">{{footer}}</p>
            </td></tr></table>
            <!--[if mso]></td></tr></table><![endif]-->
            </td></tr></table></body></html>
            """;
        return new EmailTemplate(subject, string.Join("\n\n", text), result, IncludeBrandLogo: true);
    }

    private static string Paragraph(string text) => $"<p style=\"{ParagraphStyle}\">{Encode(text).Replace("\r\n", "\n").Replace("\n", "<br>")}</p>";
    private static string Encode(string? value) => System.Net.WebUtility.HtmlEncode(value) ?? "";

    private static void ValidateLink(string? url, string? label, string publicOrigin)
    {
        if (url is null && label is null) return;
        if (string.IsNullOrWhiteSpace(label) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.Equals(uri.GetLeftPart(UriPartial.Authority), publicOrigin, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Email links must use the PocketVault HTTPS origin.");
    }

    private static DesignTokens LoadDesign()
    {
        using var stream = typeof(EmailTemplates).Assembly.GetManifestResourceStream("PocketVault.Web.Application.Email.email-tokens.json")
            ?? throw new InvalidOperationException("The generated PocketVault email design tokens are missing.");
        return JsonSerializer.Deserialize<DesignTokens>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("The generated PocketVault email design tokens are invalid.");
    }

    private sealed record DesignTokens(string Font, DesignColors Colors, InlineStyles Inline);
    private sealed record DesignColors(string Page, string Card, string TextPrimary, string Button);
    private sealed record InlineStyles(string Button);
}
