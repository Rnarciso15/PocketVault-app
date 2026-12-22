// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Application.Feedback;

public static class FeedbackEmailTemplates
{
    public static string AnswerLabel(string? value) => AnswerLabel(value, false);

    private static string AnswerLabel(string? value, bool english) => (value, english) switch
    {
        ("yes", false) => "Sim", ("partly", false) => "Em parte", ("no", false) => "Não",
        ("yes", true) => "Yes", ("partly", true) => "Partly", ("no", true) => "No",
        (_, true) => "No answer", _ => "Sem resposta"
    };

    public static TransactionalEmail Forward(string supportRecipient, FeedbackEntry entry,
        EmailLanguage language = EmailLanguage.PortuguesePortugal)
    {
        if (!FeedbackAddress.IsSafeMailbox(supportRecipient)) throw new ArgumentException("The support recipient is not a plain mailbox.", nameof(supportRecipient));
        var en = language == EmailLanguage.English;
        var replyTo = FeedbackAddress.IsSafeMailbox(entry.Email) ? entry.Email : null;
        var subject = en ? "PocketVault: new feedback" : "PocketVault: novo feedback";
        if (entry.Rating is >= 1 and <= 5) subject += $" ({entry.Rating.Value.ToString(CultureInfo.InvariantCulture)}/5)";
        string Line(string label, string? value) => $"{label}: {Value(value)}";
        string Value(string? value) => string.IsNullOrWhiteSpace(value) ? en ? "Not provided" : "Não indicado" : value;
        var template = EmailTemplates.Compose(subject, en ? "New feedback" : "Novo feedback", language,
        [
            Line(en ? "Rating" : "Classificação", entry.Rating is >= 1 and <= 5 ? $"{entry.Rating}/5" : null) + "\n" +
            Line(en ? "Received (UTC)" : "Recebido (UTC)", entry.CreatedUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)) + "\n" +
            Line(en ? "Reference" : "Referência", entry.Id.ToString("D")),
            Line(en ? "Used on" : "Onde usou", entry.UsageContext),
            Line(en ? "Ease of use" : "Facilidade de utilização", entry.Ratings.Usability?.ToString(CultureInfo.InvariantCulture)),
            Line(en ? "Help needed" : "Onde precisou de ajuda", entry.GuidanceNeeded),
            Line(en ? "Improvement priority" : "Prioridade de melhoria", entry.ImprovementPriority),
            Line(en ? "Ease by area" : "Facilidade por área", entry.AreaEase),
            Line(en ? "What is missing or bothers" : "O que falta ou incomoda", entry.PainPoints),
            Line(en ? "Time using it" : "Há quanto tempo usa", entry.UsageDuration),
            Line(en ? "Was there a moment when you felt unsure?" : "Houve algum momento em que te sentiste inseguro?", entry.Insecure),
            Line(en ? "Do you find two-factor authentication useful?" : "Consideras útil a autenticação de dois fatores?", AnswerLabel(entry.TwoFactor, en)) + "\n" +
            Line(en ? "Why?" : "Porquê?", entry.TwoFactorWhy),
            Line(en ? "Was the language clear?" : "A linguagem pareceu-te clara?", AnswerLabel(entry.Language, en)) + "\n" +
            Line(en ? "What would you change about the language?" : "Que alterações farias à linguagem?", entry.LanguageWhy),
            Line(en ? "What improvements would you suggest?" : "Que melhorias sugeres?", entry.Comment),
            Line(en ? "Name provided" : "Nome indicado", entry.Name) + "\n" + Line(en ? "Reply address" : "Email para resposta", replyTo),
            Line(en ? "Plan / version / platform (self-reported)" : "Plano / versão / plataforma (indicados pelo utilizador)", $"{Value(entry.Plan)} / {Value(entry.Version)} / {Value(entry.Platform)}"),
            en ? "Handle free-text responses with care. They may contain information provided by the sender." : "Trata as respostas de texto com cuidado. Podem conter informação introduzida pelo remetente."
        ]);
        return new TransactionalEmail(supportRecipient, template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo, replyTo);
    }

    public static TransactionalEmail Invitation(string to, string publicOrigin, string declineToken,
        EmailLanguage language = EmailLanguage.PortuguesePortugal)
    {
        if (!FeedbackAddress.IsSafeMailbox(to)) throw new ArgumentException("The recipient is not a plain mailbox.", nameof(to));
        if (!FeedbackAddress.TryReadHttpsOrigin(publicOrigin, out var origin)) throw new ArgumentException("The public origin must be an HTTPS origin.", nameof(publicOrigin));
        if (declineToken.Length != 64 || declineToken.Any(c => !char.IsAsciiHexDigitLower(c))) throw new ArgumentException("Invalid decline token.", nameof(declineToken));
        var en = language == EmailLanguage.English;
        var template = EmailTemplates.Compose(
            en ? "How are you finding PocketVault?" : "O que estás a achar do PocketVault?",
            en ? "Your feedback matters" : "A tua opinião é importante", language,
            [
                en ? "Hello," : "Olá,",
                en ? "It’s been a week since you confirmed your email. We’d like to hear how PocketVault is working for you." : "Já passou uma semana desde que confirmaste o teu email. Gostávamos de saber como tem sido a tua experiência com o PocketVault.",
                en ? "The survey takes about one minute." : "O questionário demora cerca de um minuto."
            ],
            origin + (en ? "/en/feedback/" : "/feedback/"), en ? "Share my feedback" : "Partilhar a minha opinião",
            [en ? "Taking part is optional. We send this invitation once. Please keep passwords and sensitive vault information out of your answers." : "A participação é opcional. Enviamos este convite uma única vez. Não incluas palavras-passe nem informações sensíveis do cofre nas respostas."],
            secondaryUrl: origin + (en ? "/en/feedback/#recusar=" : "/feedback/#recusar=") + declineToken,
            secondaryLabel: en ? "Decline this invitation" : "Prefiro não participar neste convite", publicOrigin: origin);
        return new TransactionalEmail(to, template.Subject, template.TextBody, template.HtmlBody, template.IncludeBrandLogo);
    }
}
