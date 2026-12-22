// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Feedback;

public sealed record ExperienceRatings(int? Usability = null, int? Performance = null, int? Design = null,
    int? Features = null, int? Value = null, int? Support = null);

public sealed record FeedbackRequest(string Category, string Comment, int? Rating = null, string? Name = null,
    string? Email = null, bool ConsentToPublish = false, bool ConsentToPublishName = false,
    ExperienceRatings? Ratings = null, int? Recommendation = null, bool UsedSupport = false,
    string ValueContext = "not-applicable", string? Plan = null, string? Version = null, string? Platform = null,
    string? Website = null, string? Insecure = null, string? TwoFactor = null, string? TwoFactorWhy = null,
    string? Language = null, string? LanguageWhy = null, string? SubmissionToken = null,
    string? UsageContext = null, string? GuidanceNeeded = null, string? ImprovementPriority = null,
    string? AreaEase = null, string? PainPoints = null, string? UsageDuration = null);

public sealed record SupportRequest(string Email, string Subject, string Category, string Message,
    string? Name = null, string? Website = null, string? Locale = null);

public sealed record FeedbackEntry(Guid Id, string Kind, string Category, string Status, DateTimeOffset CreatedUtc,
    string Comment, int? Rating, string? Name, string? Email, string? Subject, bool ConsentToPublish,
    bool ConsentToPublishName, bool Published, ExperienceRatings Ratings, int? Recommendation, bool UsedSupport,
    string ValueContext, string? Plan, string? Version, string? Platform,
    string ContextSource = "self-reported", string PrivacyNoticeVersion = "feedback-v1",
    string? Insecure = null, string? TwoFactor = null, string? TwoFactorWhy = null,
    string? Language = null, string? LanguageWhy = null, string ForwardState = "none",
    string? UsageContext = null, string? GuidanceNeeded = null, string? ImprovementPriority = null,
    string? AreaEase = null, string? PainPoints = null, string? UsageDuration = null);

/// <param name="SubmissionKeyHash">SHA-256 do identificador de uso único do formulário (idempotência); nunca o valor em claro.</param>
/// <param name="ForwardPending">Verdadeiro quando o encaminhamento para o suporte ainda tem de ser entregue ao correio persistente.</param>
public sealed record NewFeedbackEntry(FeedbackEntry Entry, byte[]? WithdrawalTokenHash, byte[]? SubmissionKeyHash = null, bool ForwardPending = false);
/// <summary><c>Delivery</c>: <c>stored</c> (só guardado e visível na administração) ou <c>queued</c> (aceite no correio persistente, entrega posterior).</summary>
public sealed record SubmissionReceipt(Guid Id, string? WithdrawalToken, string Delivery = "stored", bool Duplicate = false, bool ConfirmationQueued = false);
public sealed record FeedbackAddOutcome(bool Created, Guid Id, string ForwardState);
public sealed record FeedbackQuery(string? Kind = null, string? Category = null, string? Status = null,
    DateTimeOffset? From = null, DateTimeOffset? To = null, string? Search = null, int Offset = 0, int Limit = 20,
    string? Plan = null, string? Version = null);
public sealed record FeedbackPage(IReadOnlyList<FeedbackEntry> Items, int Total);
public sealed record PublicTestimonial(Guid Id, string Comment, string Name, int? Rating, DateTimeOffset CreatedUtc);
public sealed record FeedbackMutation(Guid AdministratorId, string Action, DateTimeOffset AtUtc);
public sealed record CountMetric(string Key, int Count);
public sealed record AverageMetric(string Key, double? Average, int Responses);
public sealed record TrendMetric(DateOnly Date, int Count, double? Average, int Responses);
public sealed record ImprovementOpportunity(string Key, double? Average, int Responses, string Basis);
public sealed record FeedbackStatistics(int Days, int TotalFeedback, int NumberOfRatings, double? AverageRating,
    int FeedbackToReview, int PendingSupport, int ApprovedTestimonials, int TotalSubmissions,
    IReadOnlyList<CountMetric> RatingDistribution, IReadOnlyList<CountMetric> Categories,
    IReadOnlyList<CountMetric> SupportStatuses, IReadOnlyList<AverageMetric> Dimensions,
    IReadOnlyList<TrendMetric> FeedbackTrend, IReadOnlyList<TrendMetric> SatisfactionTrend,
    int RecommendationResponses, double? RecommendationIndex, IReadOnlyList<ImprovementOpportunity> Opportunities,
    string SampleNotice = "Voluntary submissions; not unique participants or a representative market sample.", int NumberOfEvaluations = 0);

public interface IFeedbackStore
{
    Task AddAsync(NewFeedbackEntry entry, CancellationToken ct);
    /// <summary>Guarda com idempotência pelo identificador de envio: um segundo envio com o mesmo identificador não cria linha.</summary>
    Task<FeedbackAddOutcome> AddFeedbackAsync(NewFeedbackEntry entry, CancellationToken ct) =>
        AddAsync(entry, ct).ContinueWith(_ => new FeedbackAddOutcome(true, entry.Entry.Id, entry.ForwardPending ? "pending" : "none"), ct,
            TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    Task MarkForwardedAsync(Guid id, CancellationToken ct) => Task.CompletedTask;
    Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct);
    Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct);
    Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct);
    Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct);
    Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct);
    Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct);
    Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct);
    Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct);
    Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct);
}

/// <summary>Coloca o feedback no correio persistente (outbox) com destino fixo na configuração; nunca decidido pelo utilizador.</summary>
public interface IFeedbackForwarder
{
    bool Enabled { get; }
    Task EnqueueAsync(FeedbackEntry entry, Guid idempotencyKey, CancellationToken ct);
}

/// <summary>Convite único ao feedback (ADR-0098): idempotente e atómico com o outbox.</summary>
public interface IFeedbackInvitationStore
{
    /// <summary>Convida, no máximo uma vez por conta, as contas cujo email foi provado há pelo menos o atraso; devolve quantos emails ficaram em fila.</summary>
    Task<int> InviteDueAsync(DateTimeOffset now, FeedbackInvitationOptions settings, string publicOrigin, CancellationToken ct);
    /// <summary>Recusa pelo token do email (uso único). <c>false</c> também para tokens desconhecidos ou já usados: o HTTP responde igual.</summary>
    Task<bool> DeclineAsync(string token, CancellationToken ct);
    Task<int> PurgeAsync(DateTimeOffset before, CancellationToken ct);
}

public sealed class FeedbackForwardingException : Exception
{
    public FeedbackForwardingException() : base("Feedback forwarding is unavailable.") { }
}

public interface ISupportNotification
{
    Task NotifyAsync(Guid requestId, CancellationToken ct);
    Task<bool> ConfirmAsync(Guid requestId, string email, string? locale, CancellationToken ct);
}

public sealed class FeedbackUnavailableException : Exception
{
    public FeedbackUnavailableException() : base("Feedback persistence is unavailable.") { }
}
