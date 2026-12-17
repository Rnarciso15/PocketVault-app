// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Text;
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.Application.Kpi;

/// <summary>Junta as fontes autoritativas do servidor num único retrato agregado para o painel administrativo.</summary>
public sealed class KpiService(IKpiStore store, IFeedbackStore feedback, TimeProvider clock)
{
    public static bool IsValidPeriod(int days) => days is 7 or 30 or 90;

    /// <summary>Avisos de leitura obrigatórios (ADR-0089, AGENTS.md): o painel e o CSV mostram-nos sempre.</summary>
    public static IReadOnlyList<string> Notices { get; } =
    [
        "submissions-are-not-unique-participants",
        "voluntary-samples-do-not-represent-the-market",
        "desktop-installations-without-account-are-not-visible",
        "sync-activity-cannot-distinguish-desktop-from-web"
    ];

    public async Task<KpiSnapshot> GetAsync(int days, CancellationToken ct)
    {
        if (!IsValidPeriod(days)) throw new ArgumentOutOfRangeException(nameof(days));
        var now = clock.GetUtcNow();
        var platform = await store.ReadAsync(days, now, ct).ConfigureAwait(false);
        FeedbackKpis? summary = null;
        try
        {
            var stats = await feedback.StatisticsAsync(days, now, null, null, ct).ConfigureAwait(false);
            summary = new FeedbackKpis(stats.TotalFeedback, stats.NumberOfEvaluations, stats.AverageRating, stats.RecommendationResponses,
                stats.RecommendationIndex, stats.PendingSupport, stats.Categories);
        }
        catch (FeedbackUnavailableException) { /* Os restantes indicadores continuam disponíveis. */ }
        return new KpiSnapshot(now, days, platform, summary, Notices);
    }

    /// <summary>
    /// CSV só de agregados: nomes de métricas fixos e valores numéricos, sem texto livre. Valores não numéricos passam por
    /// <see cref="FeedbackService.CsvCell"/>, que neutraliza prefixos de fórmula; um número (mesmo negativo, como um NPS) é escrito tal e qual.
    /// </summary>
    public static string ToCsv(KpiSnapshot snapshot)
    {
        var rows = new List<(string Section, string Metric, string? Value)>
        {
            ("accounts", "active", Number(snapshot.Platform.Accounts.Active)),
            ("accounts", "verified", Number(snapshot.Platform.Accounts.Verified)),
            ("accounts", "unverified", Number(snapshot.Platform.Accounts.Unverified)),
            ("accounts", "created-in-period", Number(snapshot.Platform.Accounts.CreatedInPeriod)),
            ("accounts", "ceiling", Number(snapshot.Platform.Accounts.Ceiling)),
            ("desktop", "active-activations", Number(snapshot.Platform.Desktop.ActiveActivations)),
            ("desktop", "accounts-with-activation", Number(snapshot.Platform.Desktop.AccountsWithActivation)),
            ("desktop", "activated-in-period", Number(snapshot.Platform.Desktop.ActivatedInPeriod)),
            ("desktop", "active-sync-clients", Number(snapshot.Platform.Desktop.ActiveSyncClients)),
            ("sync", "vaults-with-encrypted-data", Number(snapshot.Platform.Sync.VaultsWithEncryptedData)),
            ("sync", "vaults-written-in-period", Number(snapshot.Platform.Sync.VaultsWrittenInPeriod)),
            ("sync", "records-changed-in-period", Number(snapshot.Platform.Sync.RecordsChangedInPeriod)),
            ("storage", "used-bytes", snapshot.Platform.Storage.UsedBytes.ToString(CultureInfo.InvariantCulture)),
            ("storage", "ceiling-bytes", snapshot.Platform.Storage.CeilingBytes?.ToString(CultureInfo.InvariantCulture)),
            ("storage", "used-percent", snapshot.Platform.Storage.UsedPercent?.ToString("0.##", CultureInfo.InvariantCulture))
        };
        if (snapshot.Feedback is { } f)
        {
            rows.Add(("feedback", "submissions", Number(f.Submissions)));
            rows.Add(("feedback", "evaluations", Number(f.Evaluations)));
            rows.Add(("feedback", "average-rating", f.AverageRating?.ToString("0.##", CultureInfo.InvariantCulture)));
            rows.Add(("feedback", "recommendation-responses", Number(f.RecommendationResponses)));
            rows.Add(("feedback", "recommendation-index", f.RecommendationIndex?.ToString("0.##", CultureInfo.InvariantCulture)));
            rows.Add(("feedback", "support-open", Number(f.SupportOpen)));
            foreach (var category in f.Categories.OrderBy(c => c.Key, StringComparer.Ordinal))
                rows.Add(("feedback-category", category.Key, Number(category.Count)));
        }
        foreach (var notice in snapshot.Notices) rows.Add(("notice", notice, null));

        var output = new StringBuilder("section,metric,value,periodDays,generatedUtc\r\n");
        foreach (var (section, metric, value) in rows)
            output.Append(string.Join(',', new[] { Cell(section), Cell(metric), Cell(value), snapshot.Days.ToString(CultureInfo.InvariantCulture),
                Cell(snapshot.GeneratedUtc.ToString("O", CultureInfo.InvariantCulture)) })).Append("\r\n");
        return output.ToString();
    }

    private static string Cell(string? value) =>
        value is not null && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out _)
            ? value
            : FeedbackService.CsvCell(value);

    private static string? Number(int? value) => value?.ToString(CultureInfo.InvariantCulture);
}
