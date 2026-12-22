// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace PocketVault.Web.Application.Feedback;

public sealed class FeedbackService(IFeedbackStore store, ISupportNotification notification, TimeProvider clock,
    IFeedbackForwarder forwarder, IFeedbackSubmissionTokens tokens, IOptions<FeedbackOptions> options)
{
    /// <summary>
    /// Guarda o feedback (ADR-0098). Idempotente pelo token de envio: repetir o mesmo token nunca cria outra linha. Com o
    /// encaminhamento ligado, só devolve sucesso depois de a mensagem estar no correio persistente; se isso falhar lança
    /// <see cref="FeedbackForwardingException"/> (a linha fica guardada e uma repetição com o mesmo token volta a tentar).
    /// </summary>
    public async Task<SubmissionReceipt> SubmitAsync(FeedbackRequest request, CancellationToken ct)
    {
        var errors = Validate(request);
        var reading = tokens.Read(request.SubmissionToken);
        var settings = options.Value;
        var now = clock.GetUtcNow();
        if (reading is null) errors["submissionToken"] = "invalid-submission-token";
        else if (now - reading.IssuedUtc < TimeSpan.FromSeconds(settings.MinimumFillSeconds)) errors["submissionToken"] = "submitted-too-fast";
        else if (now - reading.IssuedUtc > TimeSpan.FromMinutes(settings.TokenLifetimeMinutes)) errors["submissionToken"] = "submission-token-expired";
        if (errors.Count != 0) throw new FeedbackValidationException(errors);

        var forward = forwarder.Enabled;
        var entry = new FeedbackEntry(Guid.NewGuid(), "feedback", request.Category, "new", now, (request.Comment ?? "").Trim(),
            request.Rating, Clean(request.Name), Clean(request.Email), null, false,
            false, false, request.Ratings ?? new(), request.Recommendation, request.UsedSupport,
            request.ValueContext, request.Plan, Clean(request.Version), request.Platform,
            PrivacyNoticeVersion: "feedback-v4", Insecure: Clean(request.Insecure), TwoFactor: Clean(request.TwoFactor), TwoFactorWhy: Clean(request.TwoFactorWhy),
            Language: Clean(request.Language), LanguageWhy: Clean(request.LanguageWhy),
            ForwardState: forward ? "pending" : "none", UsageContext: request.UsageContext,
            GuidanceNeeded: request.GuidanceNeeded, ImprovementPriority: request.ImprovementPriority,
            AreaEase: request.AreaEase, PainPoints: request.PainPoints, UsageDuration: request.UsageDuration);
        var outcome = await store.AddFeedbackAsync(new(entry, null,
            reading!.KeyHash(), forward), ct);

        if (!outcome.Created)
        {
            // Repetição do mesmo envio: nunca cria nova linha; o segredo de retirada só foi mostrado na primeira resposta.
            if (outcome.ForwardState != "pending") return new(outcome.Id, null, outcome.ForwardState == "queued" ? "queued" : "stored", true);
            entry = await store.FindAsync(outcome.Id, ct) ?? throw new FeedbackUnavailableException();
        }
        if (!forward) return new(outcome.Id, null, "stored", !outcome.Created);

        try { await forwarder.EnqueueAsync(entry, reading!.ForwardKey(), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { throw new FeedbackForwardingException(); }
        // A mensagem já está aceite no correio persistente: uma falha a marcar o estado não a desfaz nem a esconde.
        try { await store.MarkForwardedAsync(outcome.Id, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { /* A repetição reutiliza a mesma chave de idempotência: o outbox não enfileira uma segunda cópia. */ }
        return new(outcome.Id, null, "queued", !outcome.Created);
    }

    public async Task<SubmissionReceipt> SubmitSupportAsync(SupportRequest request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        Text(errors, "message", request.Message, 1, 4000);
        Text(errors, "subject", request.Subject, 1, 160);
        Text(errors, "name", request.Name, 0, 80);
        var email = request.Email?.Trim() ?? "";
        if (!Email(email, required: true) || !FeedbackAddress.IsSafeMailbox(email)) errors["email"] = "invalid-email";
        if (request.Category is not ("technical" or "account" or "privacy" or "other")) errors["category"] = "invalid-category";
        if (!string.IsNullOrEmpty(request.Website)) errors["website"] = "invalid-request";
        if (errors.Count != 0) throw new FeedbackValidationException(errors);
        var id = Guid.NewGuid();
        await store.AddAsync(new(new(id, "support", request.Category, "new", clock.GetUtcNow(), request.Message.Trim(),
            null, Clean(request.Name), email, request.Subject.Trim(), false, false, false, new(), null,
            false, "not-applicable", null, null, null), null), ct);
        // A submissão já está guardada: uma indisponibilidade do correio não obriga a repetir o pedido.
        try { await notification.NotifyAsync(id, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { /* O adaptador regista apenas o identificador e um resultado genérico. */ }
        var confirmationQueued = false;
        try { confirmationQueued = await notification.ConfirmAsync(id, email, request.Locale, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { /* O pedido continua disponível no painel. */ }
        return new(id, null, ConfirmationQueued: confirmationQueued);
    }

    public static Dictionary<string, string> Validate(FeedbackRequest request)
    {
        var errors = new Dictionary<string, string>();
        if (request.Category is not ("problem" or "suggestion" or "experience")) errors["category"] = "invalid-category";
        if (request.UsageContext is not (null or "desktop" or "web" or "extension" or "multiple" or "not-used"))
            errors["usageContext"] = "invalid-choice";
        if (request.GuidanceNeeded is not (null or "installation" or "vault" or "account" or "sync-extension" or "recovery" or "none"))
            errors["guidanceNeeded"] = "invalid-choice";
        if (request.ImprovementPriority is not (null or "usability" or "instructions" or "performance" or "features" or "support" or "none"))
            errors["improvementPriority"] = "invalid-choice";
        if (request.UsageDuration is not (null or "first-day" or "week" or "month" or "longer")) errors["usageDuration"] = "invalid-choice";
        if (!ValidAreaEase(request.AreaEase)) errors["areaEase"] = "invalid-choice";
        if (!ValidPainPoints(request.PainPoints)) errors["painPoints"] = "invalid-choice";
        if (request.Rating is null) errors["rating"] = "rating-required";
        Text(errors, "insecure", request.Insecure, 0, 500);
        Choice(errors, "twoFactor", request.TwoFactor);
        Text(errors, "twoFactorWhy", request.TwoFactorWhy, 0, 500);
        Choice(errors, "language", request.Language);
        Text(errors, "languageWhy", request.LanguageWhy, 0, 500);
        Text(errors, "comment", request.Comment ?? "", 0, 4000);
        Text(errors, "name", request.Name, 0, 80);
        Text(errors, "version", request.Version, 0, 40);
        if (!Email(request.Email, false) || !string.IsNullOrWhiteSpace(request.Email) && !FeedbackAddress.IsSafeMailbox(request.Email.Trim()))
            errors["email"] = "invalid-email";
        if (request.Rating is < 1 or > 5) errors["rating"] = "invalid-rating";
        if (request.Recommendation is < 0 or > 10) errors["recommendation"] = "invalid-recommendation";
        var ratings = request.Ratings ?? new();
        if (new[] { ratings.Usability, ratings.Performance, ratings.Design, ratings.Features, ratings.Value, ratings.Support }.Any(v => v is < 1 or > 5))
            errors["ratings"] = "invalid-rating";
        if (!request.UsedSupport && ratings.Support.HasValue) errors["ratings.support"] = "support-not-used";
        if (request.ValueContext is not ("free" or "paid" or "not-applicable")) errors["valueContext"] = "invalid-value-context";
        if (request.ValueContext == "not-applicable" && ratings.Value.HasValue) errors["ratings.value"] = "value-not-applicable";
        if (request.Plan is not (null or "free" or "lifetime-local" or "pro-cloud")) errors["plan"] = "invalid-plan";
        if (request.Platform is not (null or "desktop" or "web")) errors["platform"] = "invalid-platform";
        if (request.ConsentToPublishName && (!request.ConsentToPublish || string.IsNullOrWhiteSpace(request.Name))) errors["consentToPublishName"] = "name-consent-requires-name-and-publication";
        if (!string.IsNullOrEmpty(request.Website)) errors["website"] = "invalid-request";
        return errors;
    }

    public static byte[]? HashWithdrawalToken(string? token)
    {
        if (token is null || token.Length != 64 || token.Any(c => !char.IsAsciiHexDigit(c))) return null;
        return SHA256.HashData(Convert.FromHexString(token));
    }

    public static bool ValidQuery(FeedbackQuery query) => query.Offset is >= 0 and <= 1_000_000 && query.Limit is >= 1 and <= 100
        && query.Kind is null or "feedback" or "support" && query.Status is null or "new" or "reviewing" or "resolved"
        && query.Category is null or "problem" or "suggestion" or "experience" or "technical" or "account" or "privacy" or "other"
        && (query.Search is null || query.Search.Length <= 100) && (query.From is null || query.To is null || query.From <= query.To)
        && query.Plan is null or "free" or "lifetime-local" or "pro-cloud" && (query.Version is null || query.Version.Length <= 40);

    public static string CsvCell(string? value)
    {
        value ??= "";
        if (value.TrimStart().StartsWithAny('=', '+', '-', '@', '\t', '\r', '\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static readonly string[] EaseAreas = ["install", "account", "import", "extension", "web"];
    private static readonly string[] PainChoices = ["sync", "import", "sharing", "design", "speed", "extension", "other", "none"];

    /// <summary>«área:nota» separados por vírgula, só áreas conhecidas, sem repetições e notas de 1 a 5.</summary>
    internal static bool ValidAreaEase(string? value)
    {
        if (string.IsNullOrEmpty(value)) return true;
        if (value.Length > 64) return false;
        var seen = new HashSet<string>();
        foreach (var part in value.Split(','))
        {
            var pair = part.Split(':');
            if (pair.Length != 2 || Array.IndexOf(EaseAreas, pair[0]) < 0 || !seen.Add(pair[0])) return false;
            if (pair[1].Length != 1 || pair[1][0] is < '1' or > '5') return false;
        }
        return true;
    }

    /// <summary>Códigos conhecidos separados por vírgula, sem repetições; «none» não se mistura com outros.</summary>
    internal static bool ValidPainPoints(string? value)
    {
        if (string.IsNullOrEmpty(value)) return true;
        if (value.Length > 64) return false;
        var parts = value.Split(',');
        var seen = new HashSet<string>();
        foreach (var part in parts) if (Array.IndexOf(PainChoices, part) < 0 || !seen.Add(part)) return false;
        return !(seen.Contains("none") && seen.Count > 1);
    }

    private static void Choice(Dictionary<string, string> errors, string field, string? value)
    {
        if (!string.IsNullOrEmpty(value) && value is not ("yes" or "partly" or "no")) errors[field] = "invalid-answer";
    }
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static bool Email(string? value, bool required)
    {
        if (string.IsNullOrWhiteSpace(value)) return !required;
        return value.Length <= 254 && !value.Any(char.IsControl) && MailAddress.TryCreate(value, out var address)
            && string.Equals(address.Address, value, StringComparison.OrdinalIgnoreCase);
    }
    private static void Text(Dictionary<string, string> errors, string field, string? value, int min, int max)
    {
        if ((value?.Trim().Length ?? 0) < min || (value?.Length ?? 0) > max || value?.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')) == true)
            errors[field] = "invalid-length-or-characters";
    }
}

public sealed class FeedbackValidationException(IReadOnlyDictionary<string, string> errors) : Exception("Invalid feedback fields.")
{
    public IReadOnlyDictionary<string, string> Errors { get; } = errors;
}

internal static class CsvTextExtensions
{
    internal static bool StartsWithAny(this string value, params char[] characters) => value.Length != 0 && characters.Contains(value[0]);
}
