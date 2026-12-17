// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using Microsoft.AspNetCore.RateLimiting;
using PocketVault.Web.Administration;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Application.Kpi;
using PocketVault.Web.Infrastructure.Kpi;

namespace PocketVault.Web.Kpi;

/// <summary>
/// Indicadores agregados para o painel <c>/admin</c> (ADR-0096). Só sessão administrativa com a permissão de leitura de apoio ao cliente;
/// um bearer do Desktop ou da extensão nunca autoriza aqui. A exportação exige MFA recente. Tudo é calculado no servidor.
/// </summary>
internal static class KpiEndpoints
{
    internal static IServiceCollection AddPocketVaultKpis(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("PocketVaultAuth")))
            services.AddScoped<IKpiStore, UnavailableKpiStore>();
        else
            services.AddScoped<IKpiStore, SqlServerKpiStore>();
        services.AddScoped<KpiService>();
        return services;
    }

    internal static void MapAdminKpis(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/kpis").WithMetadata(new AdminEndpoint());
        group.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (KpiUnavailableException) { return AdminHttpSecurity.Error(503, "kpis-unavailable"); }
        });

        group.MapGet("", async (HttpContext http, KpiService service, CancellationToken ct) =>
        {
            if (!TryPeriod(http, out var days)) return AdminHttpSecurity.Error(400, "invalid-period");
            return Results.Ok(ToDto(await service.GetAsync(days, ct)));
        }).RequireAdmin(AdminPermission.CustomerSupportRead).RequireRateLimiting("admin-diagnostics");

        group.MapGet("/export", async (HttpContext http, KpiService service, CancellationToken ct) =>
        {
            if (!TryPeriod(http, out var days)) return AdminHttpSecurity.Error(400, "invalid-period");
            var csv = KpiService.ToCsv(await service.GetAsync(days, ct));
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", "pocketvault-kpis.csv");
        }).RequireAdmin(AdminPermission.CustomerSupportRead, recentMfa: true).RequireRateLimiting("admin-diagnostics");
    }

    private static bool TryPeriod(HttpContext http, out int days)
    {
        days = 30;
        var raw = http.Request.Query["days"].FirstOrDefault();
        return raw is null || (int.TryParse(raw, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out days) && KpiService.IsValidPeriod(days));
    }

    private static object ToDto(KpiSnapshot s) => new
    {
        generatedUtc = s.GeneratedUtc, days = s.Days,
        accounts = new { active = s.Platform.Accounts.Active, verified = s.Platform.Accounts.Verified, unverified = s.Platform.Accounts.Unverified,
            createdInPeriod = s.Platform.Accounts.CreatedInPeriod, ceiling = s.Platform.Accounts.Ceiling },
        desktop = new { activeActivations = s.Platform.Desktop.ActiveActivations, accountsWithActivation = s.Platform.Desktop.AccountsWithActivation,
            activatedInPeriod = s.Platform.Desktop.ActivatedInPeriod, activeSyncClients = s.Platform.Desktop.ActiveSyncClients },
        sync = new { vaultsWithEncryptedData = s.Platform.Sync.VaultsWithEncryptedData, vaultsWrittenInPeriod = s.Platform.Sync.VaultsWrittenInPeriod,
            recordsChangedInPeriod = s.Platform.Sync.RecordsChangedInPeriod },
        storage = new { usedBytes = s.Platform.Storage.UsedBytes, ceilingBytes = s.Platform.Storage.CeilingBytes, usedPercent = s.Platform.Storage.UsedPercent },
        feedback = s.Feedback is null ? null : new
        {
            submissions = s.Feedback.Submissions, evaluations = s.Feedback.Evaluations, averageRating = s.Feedback.AverageRating,
            recommendation = new { count = s.Feedback.RecommendationResponses, score = s.Feedback.RecommendationIndex },
            supportOpen = s.Feedback.SupportOpen,
            categories = s.Feedback.Categories.Select(c => new { category = c.Key, c.Count })
        },
        notices = s.Notices
    };
}
