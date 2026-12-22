// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.Infrastructure.Feedback;

public sealed class SqlServerFeedbackStore(SqlServerConnectionProvider provider) : IFeedbackStore
{
    private readonly string _connectionString = provider?.ConnectionString ?? throw new ArgumentNullException(nameof(provider));

    public Task AddAsync(NewFeedbackEntry item, CancellationToken ct) => Run(async db =>
    {
        var e = item.Entry;
        db.Submissions.Add(new FeedbackSubmissionRow
        {
            Id = e.Id, Kind = e.Kind, Category = e.Category, Status = e.Status, CreatedUtc = e.CreatedUtc,
            Comment = e.Comment, Rating = e.Rating, Name = e.Name, Email = e.Email, Subject = e.Subject,
            ConsentToPublish = e.ConsentToPublish, ConsentToPublishName = e.ConsentToPublishName,
            Usability = e.Ratings.Usability, Performance = e.Ratings.Performance, Design = e.Ratings.Design,
            Features = e.Ratings.Features, Value = e.Ratings.Value, Support = e.Ratings.Support,
            Recommendation = e.Recommendation, UsedSupport = e.UsedSupport, ValueContext = e.ValueContext,
            Plan = e.Plan, Version = e.Version, Platform = e.Platform, WithdrawalHash = item.WithdrawalTokenHash,
            PrivacyNoticeVersion = e.PrivacyNoticeVersion, Insecure = e.Insecure, TwoFactor = e.TwoFactor, TwoFactorWhy = e.TwoFactorWhy,
            Language = e.Language, LanguageWhy = e.LanguageWhy,
            UsageContext = e.UsageContext, GuidanceNeeded = e.GuidanceNeeded, ImprovementPriority = e.ImprovementPriority,
            AreaEase = e.AreaEase, PainPoints = e.PainPoints, UsageDuration = e.UsageDuration,
            SubmissionKeyHash = item.SubmissionKeyHash, ForwardState = e.ForwardState
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return true;
    }, ct);

    public Task<FeedbackAddOutcome> AddFeedbackAsync(NewFeedbackEntry item, CancellationToken ct) => Run(async db =>
    {
        var key = item.SubmissionKeyHash;
        if (key is { Length: not 32 }) throw new ArgumentException("Invalid submission key.");
        if (key is not null && await FindByKeyAsync(db, key, ct).ConfigureAwait(false) is { } existing) return new FeedbackAddOutcome(false, existing.Id, existing.ForwardState);
        try
        {
            await AddAsync(item, ct).ConfigureAwait(false);
            return new FeedbackAddOutcome(true, item.Entry.Id, item.Entry.ForwardState);
        }
        catch (FeedbackUnavailableException) when (key is not null)
        {
            // Duas submissões simultâneas com o mesmo token: o índice único deixa passar uma só.
            if (await FindByKeyAsync(db, key, ct).ConfigureAwait(false) is { } winner) return new FeedbackAddOutcome(false, winner.Id, winner.ForwardState);
            throw;
        }
    }, ct);

    private static Task<FeedbackSubmissionRow?> FindByKeyAsync(FeedbackDbContext db, byte[] key, CancellationToken ct) =>
        db.Submissions.Where(x => x.SubmissionKeyHash == key).SingleOrDefaultAsync(ct);

    public Task MarkForwardedAsync(Guid id, CancellationToken ct) => Run(async db =>
        await db.Submissions.Where(x => x.Id == id && x.ForwardState == "pending")
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ForwardState, "queued"), ct).ConfigureAwait(false) >= 0, ct);

    public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => Run(async db =>
    {
        if (!FeedbackService.ValidQuery(query)) throw new ArgumentException("Invalid feedback query.");
        var filtered = Filter(db.Submissions, query);
        var total = await filtered.CountAsync(ct).ConfigureAwait(false);
        var rows = await filtered.OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id)
            .Skip(query.Offset).Take(query.Limit).Select(EntryProjection).ToArrayAsync(ct).ConfigureAwait(false);
        return new FeedbackPage(rows, total);
    }, ct);

    public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => Run(async db =>
    {
        return await db.Submissions.Where(x => x.Id == id).Select(EntryProjection).SingleOrDefaultAsync(ct).ConfigureAwait(false);
    }, ct);

    public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct)
    {
        if (status is not ("new" or "reviewing" or "resolved")) throw new ArgumentException("Invalid feedback status.");
        return Mutate(id, mutation, db => db.Submissions.Where(x => x.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, status), ct), ct);
    }

    public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) =>
        Mutate(id, mutation, db => db.Submissions.Where(x => x.Id == id).ExecuteDeleteAsync(ct), ct);

    public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) =>
        Mutate(id, mutation, db => db.Submissions.Where(x => x.Id == id && x.Kind == "feedback"
                && (!published || (x.ConsentToPublish && x.WithdrawnUtc == null && x.WithdrawalHash != null)))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Published, published), ct), ct);

    private Task<bool> Mutate(Guid id, FeedbackMutation mutation, Func<FeedbackDbContext, Task<int>> write, CancellationToken ct) =>
        Run(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var changed = await write(db).ConfigureAwait(false) > 0;
            if (changed) await AuditAsync(db, id, mutation, ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }, ct);

    public Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct)
    {
        if (tokenHash is not { Length: 32 }) return Task.FromResult(false);
        return Run(async db => await db.Submissions.Where(x => x.Id == id && x.WithdrawalHash == tokenHash)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsentToPublish, false)
                .SetProperty(x => x.ConsentToPublishName, false).SetProperty(x => x.Published, false)
                .SetProperty(x => x.WithdrawnUtc, x => x.WithdrawnUtc ?? DateTimeOffset.UtcNow), ct).ConfigureAwait(false) > 0, ct);
    }

    public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => Run<IReadOnlyList<PublicTestimonial>>(async db =>
        await db.Submissions.Where(x => x.Kind == "feedback" && x.Published && x.ConsentToPublish
                && x.WithdrawnUtc == null && x.WithdrawalHash != null)
            .OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id).Take(12)
            .Select(x => new PublicTestimonial(x.Id, x.Comment,
                x.ConsentToPublishName ? x.Name ?? "Anonymous" : "Anonymous", x.Rating, x.CreatedUtc))
            .ToArrayAsync(ct).ConfigureAwait(false), ct);

    public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) =>
        Run(async db =>
        {
            if (days is not (7 or 30 or 90)) throw new ArgumentException("Invalid statistics period.");
            var since = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1 - days), TimeSpan.Zero);
            var rows = db.Submissions.Where(x => x.CreatedUtc >= since && x.CreatedUtc < now
                && (plan == null || x.Plan == plan) && (version == null || x.Version == version));
            var totals = await rows.GroupBy(_ => 1).Select(g => new
            {
                Total = g.Count(),
                Feedback = g.Count(x => x.Kind == "feedback"),
                Ratings = g.Count(x => x.Kind == "feedback" && x.Rating != null),
                Average = g.Average(x => x.Kind == "feedback" ? (double?)x.Rating : null),
                Review = g.Count(x => x.Kind == "feedback" && x.Status != "resolved"),
                PendingSupport = g.Count(x => x.Kind == "support" && x.Status != "resolved"),
                Published = g.Count(x => x.Published && x.ConsentToPublish && x.WithdrawnUtc == null),
                RecommendationResponses = g.Count(x => x.Recommendation != null),
                RecommendationIndex = g.Average(x => x.Recommendation == null ? (decimal?)null
                    : x.Recommendation >= 9 ? 100m : x.Recommendation <= 6 ? -100m : 0m),
                Evaluations = g.Count(x => x.Kind == "feedback" && (x.Rating != null || x.Usability != null || x.Performance != null
                    || x.Design != null || x.Features != null || x.Value != null || x.Support != null || x.Recommendation != null)),
                UsabilityAverage = g.Average(x => x.Kind == "feedback" ? (double?)x.Usability : null),
                UsabilityCount = g.Count(x => x.Kind == "feedback" && x.Usability != null),
                PerformanceAverage = g.Average(x => x.Kind == "feedback" ? (double?)x.Performance : null),
                PerformanceCount = g.Count(x => x.Kind == "feedback" && x.Performance != null),
                DesignAverage = g.Average(x => x.Kind == "feedback" ? (double?)x.Design : null),
                DesignCount = g.Count(x => x.Kind == "feedback" && x.Design != null),
                FeaturesAverage = g.Average(x => x.Kind == "feedback" ? (double?)x.Features : null),
                FeaturesCount = g.Count(x => x.Kind == "feedback" && x.Features != null),
                ValueAverage = g.Average(x => x.Kind == "feedback" ? (double?)x.Value : null),
                ValueCount = g.Count(x => x.Kind == "feedback" && x.Value != null),
                SupportAverage = g.Average(x => x.Kind == "feedback" ? (double?)x.Support : null),
                SupportCount = g.Count(x => x.Kind == "feedback" && x.Support != null)
            }).SingleOrDefaultAsync(ct).ConfigureAwait(false);

            var feedback = rows.Where(x => x.Kind == "feedback");
            var ratingGroups = await feedback.Where(x => x.Rating != null).GroupBy(x => x.Rating)
                .Select(g => new { Rating = g.Key, Count = g.Count() }).ToArrayAsync(ct).ConfigureAwait(false);
            var distribution = ratingGroups.Select(x => new CountMetric(x.Rating!.Value.ToString(CultureInfo.InvariantCulture), x.Count)).ToArray();
            var categories = await feedback.GroupBy(x => x.Category).Select(g => new CountMetric(g.Key, g.Count()))
                .ToArrayAsync(ct).ConfigureAwait(false);
            var statuses = await rows.Where(x => x.Kind == "support").GroupBy(x => x.Status)
                .Select(g => new CountMetric(g.Key, g.Count())).ToArrayAsync(ct).ConfigureAwait(false);
            var trendGroups = await feedback.GroupBy(x => x.CreatedUtc.Date).OrderBy(g => g.Key)
                .Select(g => new { Date = g.Key, Count = g.Count(), Average = g.Average(x => (double?)x.Rating), Responses = g.Count(x => x.Rating != null) })
                .ToArrayAsync(ct).ConfigureAwait(false);
            var trend = trendGroups.Select(x => new TrendMetric(DateOnly.FromDateTime(x.Date), x.Count, x.Average, x.Responses)).ToArray();

            List<AverageMetric> dimensions = totals is { Feedback: > 0 } ?
            [
                new("usability", totals.UsabilityAverage, totals.UsabilityCount),
                new("performance", totals.PerformanceAverage, totals.PerformanceCount),
                new("design", totals.DesignAverage, totals.DesignCount),
                new("features", totals.FeaturesAverage, totals.FeaturesCount),
                new("value", totals.ValueAverage, totals.ValueCount),
                new("support", totals.SupportAverage, totals.SupportCount)
            ] : [];
            var contexts = await feedback.Where(x => x.ValueContext == "free" || x.ValueContext == "paid").GroupBy(x => x.ValueContext)
                .Select(g => new AverageMetric("value-" + g.Key, g.Average(x => (double?)x.Value), g.Count(x => x.Value != null)))
                .ToArrayAsync(ct).ConfigureAwait(false);
            dimensions.AddRange(contexts);
            var opportunities = dimensions.Where(d => d.Average.HasValue && d.Responses >= 3).OrderBy(d => d.Average).Take(3)
                .Select(d => new ImprovementOpportunity(d.Key, d.Average, d.Responses, "lowest-average; minimum 3 valid responses; exploratory"))
                .Concat(categories.Where(c => c.Key == "problem").Select(c => new ImprovementOpportunity("problem", null, c.Count, "reported-problem-submissions"))).ToArray();
            return new FeedbackStatistics(days, totals?.Feedback ?? 0, totals?.Ratings ?? 0, totals?.Average,
                totals?.Review ?? 0, totals?.PendingSupport ?? 0, totals?.Published ?? 0, totals?.Total ?? 0,
                distribution, categories, statuses, dimensions, trend, trend, totals?.RecommendationResponses ?? 0,
                totals is { RecommendationResponses: >= 10 } ? (double?)totals.RecommendationIndex : null,
                opportunities, NumberOfEvaluations: totals?.Evaluations ?? 0);
        }, ct);

    public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct) => Run(async db =>
    {
        // Lote limitado e operação explícita; a auditoria confirma-se na mesma transação.
        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var changed = await db.Submissions.Where(x => x.CreatedUtc < before).OrderBy(x => x.CreatedUtc).ThenBy(x => x.Id)
            .Take(1000).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        if (changed > 0) await AuditAsync(db, Guid.Empty, mutation, ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return changed;
    }, ct);

    private static async Task AuditAsync(FeedbackDbContext db, Guid id, FeedbackMutation mutation, CancellationToken ct)
    {
        db.Audit.Add(new FeedbackAuditRow
        {
            Id = Guid.NewGuid(), SubmissionId = id, AdministratorId = mutation.AdministratorId,
            Action = mutation.Action, AtUtc = mutation.AtUtc
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private static IQueryable<FeedbackSubmissionRow> Filter(IQueryable<FeedbackSubmissionRow> rows, FeedbackQuery query) =>
        rows.Where(x => (query.Kind == null || x.Kind == query.Kind)
            && (query.Category == null || x.Category == query.Category)
            && (query.Status == null || x.Status == query.Status)
            && (query.From == null || x.CreatedUtc >= query.From)
            && (query.To == null || x.CreatedUtc < query.To)
            && (query.Plan == null || x.Plan == query.Plan)
            && (query.Version == null || x.Version == query.Version)
            && (query.Search == null || x.Comment.Contains(query.Search) || (x.Subject ?? "").Contains(query.Search)));

    private static readonly Expression<Func<FeedbackSubmissionRow, FeedbackEntry>> EntryProjection = row =>
        new(row.Id, row.Kind, row.Category, row.Status, row.CreatedUtc, row.Comment, row.Rating, row.Name, row.Email, row.Subject,
            row.ConsentToPublish, row.ConsentToPublishName, row.Published,
            new(row.Usability, row.Performance, row.Design, row.Features, row.Value, row.Support),
            row.Recommendation, row.UsedSupport, row.ValueContext, row.Plan, row.Version, row.Platform,
            "self-reported", row.PrivacyNoticeVersion, row.Insecure, row.TwoFactor, row.TwoFactorWhy, row.Language, row.LanguageWhy, row.ForwardState,
            row.UsageContext, row.GuidanceNeeded, row.ImprovementPriority, row.AreaEase, row.PainPoints, row.UsageDuration);

    private async Task<T> Run<T>(Func<FeedbackDbContext, Task<T>> action, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_connectionString)) throw new FeedbackUnavailableException();
            await using var db = new FeedbackDbContext(new DbContextOptionsBuilder<FeedbackDbContext>()
                .UseSqlServer(_connectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
            // Mantém uma ligação por operação, incluindo as várias agregações das estatísticas.
            await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
            return await action(db).ConfigureAwait(false);
        }
        catch (Exception error) when (SqlServerStoreFailures.IsDatabaseFailure(error)) { throw new FeedbackUnavailableException(); }
        catch (InvalidOperationException) { throw new FeedbackUnavailableException(); }
    }
}
