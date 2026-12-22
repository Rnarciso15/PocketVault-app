// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;

namespace PocketVault.Web.Application.Feedback;

public sealed class FeedbackAdminService(IFeedbackStore store, TimeProvider clock)
{
    private const int ExportPageSize = 100;
    private const int MaximumExportRows = 5000;

    public Task<FeedbackStatistics> GetStatisticsAsync(int days, string? plan, string? version, CancellationToken ct) =>
        store.StatisticsAsync(days, clock.GetUtcNow(), plan, version, ct);

    public async Task<string?> TryExportCsvAsync(FeedbackQuery query, CancellationToken ct)
    {
        var first = await store.ReadAsync(query with { Offset = 0, Limit = ExportPageSize }, ct);
        if (first.Total > MaximumExportRows) return null;

        var output = new StringBuilder("id,kind,category,status,createdUtc,rating,comment,name,email,subject,plan,version,platform,contextSource,usability,performance,design,features,value,support,valueContext,usedSupport,recommendation,consentToPublish,consentToPublishName,published,usageContext,guidanceNeeded,improvementPriority,areaEase,painPoints,usageDuration\r\n");
        for (var offset = 0; offset < first.Total; offset += ExportPageSize)
        {
            var page = offset == 0 ? first : await store.ReadAsync(query with { Offset = offset, Limit = ExportPageSize }, ct);
            foreach (var entry in page.Items)
                output.AppendLine(string.Join(',', new[]
                {
                    entry.Id.ToString("D"), entry.Kind, entry.Category, entry.Status, entry.CreatedUtc.ToString("O"), Number(entry.Rating),
                    entry.Comment, entry.Name, entry.Email, entry.Subject, entry.Plan, entry.Version, entry.Platform, entry.ContextSource,
                    Number(entry.Ratings.Usability), Number(entry.Ratings.Performance), Number(entry.Ratings.Design),
                    Number(entry.Ratings.Features), Number(entry.Ratings.Value), Number(entry.Ratings.Support), entry.ValueContext,
                    entry.UsedSupport.ToString(), Number(entry.Recommendation), entry.ConsentToPublish.ToString(),
                    entry.ConsentToPublishName.ToString(), entry.Published.ToString(), entry.UsageContext, entry.GuidanceNeeded, entry.ImprovementPriority, entry.AreaEase, entry.PainPoints, entry.UsageDuration
                }.Select(FeedbackService.CsvCell)));
        }

        return output.ToString();
    }

    public async Task<(int Deleted, int RetentionDays)> DeleteExpiredAsync(int configuredDays, FeedbackMutation mutation, CancellationToken ct)
    {
        var days = Math.Clamp(configuredDays, 30, 3650);
        var deleted = await store.DeleteExpiredAsync(clock.GetUtcNow().AddDays(-days), mutation, ct);
        return (deleted, days);
    }

    private static string? Number(int? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
