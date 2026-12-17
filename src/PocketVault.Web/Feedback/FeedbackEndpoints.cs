// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using PocketVault.Web.Administration;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Auth;
using PocketVault.Web.Infrastructure.Feedback;

namespace PocketVault.Web.Feedback;

public static class FeedbackEndpoints
{
    /// <summary>Tamanho máximo do corpo dos pedidos de feedback/suporte; vale no middleware e como metadado dos endpoints POST.</summary>
    private const int MaximumBodyBytes = 32 * 1024;

    public static IServiceCollection AddPocketVaultFeedback(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("PocketVaultAuth")))
            services.AddScoped<IFeedbackStore, UnavailableFeedbackStore>();
        else
            services.AddScoped<IFeedbackStore, SqlServerFeedbackStore>();
        services.AddScoped<ISupportNotification, SupportNotification>();
        // ADR-0098: opções validadas no arranque (Options Pattern), token de envio, encaminhamento e convite único.
        services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<FeedbackOptions>>(_ => new FeedbackOptionsValidator(configuration));
        services.AddOptions<FeedbackOptions>().Bind(configuration.GetSection(FeedbackOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IFeedbackSubmissionTokens, FeedbackSubmissionTokens>();
        services.AddSingleton<IFeedbackForwarder, SqlServerFeedbackForwarder>();
        var authConnection = configuration.GetConnectionString("PocketVaultAuth");
        if (!string.IsNullOrWhiteSpace(authConnection))
            services.AddSingleton<IFeedbackInvitationStore>(provider => new SqlServerFeedbackInvitationStore(authConnection,
                provider.GetRequiredService<PocketVault.Web.Infrastructure.Email.SqlServerEmailOutbox>()));
        else services.AddSingleton<IFeedbackInvitationStore, UnavailableFeedbackInvitationStore>();
        services.AddHostedService<FeedbackInvitationWorker>();
        // Prazo de conservação aplicado todos os dias, sem depender de uma ação manual na administração.
        services.AddHostedService<FeedbackRetentionWorker>();
        services.AddScoped<FeedbackService>();
        services.AddScoped<FeedbackAdminService>();
        return services;
    }

    public static void AddFeedbackRateLimits(this RateLimiterOptions options)
    {
        options.AddPolicy(AccountRateLimitPolicies.FeedbackSubmitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            PocketVault.Web.Auth.ClientOrigin.Key(context),
            _ => new() { PermitLimit = AccountRateLimitSettings.FeedbackSubmitPerOriginPer10Minutes, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
        options.AddPolicy("feedback-read", context => RateLimitPartition.GetFixedWindowLimiter(
            PocketVault.Web.Auth.ClientOrigin.Key(context),
            _ => new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        options.AddPolicy("feedback-withdraw", context => RateLimitPartition.GetFixedWindowLimiter(
            PocketVault.Web.Auth.ClientOrigin.Key(context),
            _ => new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    }

    public static WebApplication UsePocketVaultFeedbackBoundary(this WebApplication app)
    {
        app.Use(async (http, next) =>
        {
            var path = http.Request.Path;
            if (!path.StartsWithSegments("/api/feedback") && !path.StartsWithSegments("/api/support") && !path.StartsWithSegments("/api/testimonials"))
            { await next(); return; }
            http.Response.Headers.CacheControl = "no-store, max-age=0";
            http.Response.Headers.Pragma = "no-cache";
            try
            {
                var environment = http.RequestServices.GetRequiredService<IHostEnvironment>();
                var localDevelopment = environment.IsDevelopment() && http.Connection.RemoteIpAddress is { } remote
                    && System.Net.IPAddress.IsLoopback(remote) && http.Request.Host.Host is "localhost" or "127.0.0.1" or "::1";
                if (!http.Request.IsHttps && !localDevelopment)
                { await Error(400, "https-required").ExecuteAsync(http); return; }
                if (!HttpMethods.IsGet(http.Request.Method))
                {
                    const int maximum = MaximumBodyBytes;
                    if (http.Request.ContentLength > maximum) { await Error(413, "payload-too-large").ExecuteAsync(http); return; }
                    http.Request.EnableBuffering(maximum + 1, maximum + 1);
                    var buffer = new byte[4096];
                    try
                    {
                        var total = 0; int read;
                        while ((read = await http.Request.Body.ReadAsync(buffer, http.RequestAborted)) > 0)
                        { total += read; if (total > maximum) { await Error(413, "payload-too-large").ExecuteAsync(http); return; } }
                        http.Request.Body.Position = 0;
                    }
                    finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer); }
                }
                await next();
            }
            catch (FeedbackValidationException exception)
            {
                await Results.Problem(statusCode: 400, title: "invalid-feedback", extensions: new Dictionary<string, object?> { ["errors"] = exception.Errors }).ExecuteAsync(http);
            }
            catch (FeedbackUnavailableException) { await Error(503, "feedback-unavailable").ExecuteAsync(http); }
            // O feedback ficou guardado mas não foi aceite pelo correio persistente: nunca é apresentado como sucesso.
            catch (FeedbackForwardingException) { await Error(503, "feedback-forwarding-unavailable").ExecuteAsync(http); }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested) { }
            catch (BadHttpRequestException) { await Error(400, "invalid-request").ExecuteAsync(http); }
            catch (System.Text.Json.JsonException) { await Error(400, "invalid-request").ExecuteAsync(http); }
            catch (IOException) { await Error(413, "payload-too-large").ExecuteAsync(http); }
            catch (Exception)
            {
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PocketVault.Feedback")
                    .LogError(new EventId(4512, "FeedbackRequestFailed"), "Feedback request failed. Trace {Trace}", http.TraceIdentifier);
                await Error(500, "feedback-error").ExecuteAsync(http);
            }
        });
        return app;
    }

    public static void MapPocketVaultFeedback(this WebApplication app)
    {
        app.MapGet("/api/feedback/token", (HttpContext http, IAntiforgery antiforgery, IFeedbackSubmissionTokens tokens) =>
            Results.Ok(new { requestToken = antiforgery.GetAndStoreTokens(http).RequestToken, submissionToken = tokens.Issue() })).RequireRateLimiting("feedback-read");
        app.MapPost("/api/feedback", async (FeedbackRequest request, HttpContext http, FeedbackService service, CancellationToken ct) =>
        {
            if (!SubmissionEnabled(http)) return Error(503, "feedback-not-enabled");
            return Results.Ok(await service.SubmitAsync(request, ct));
        }).RequirePocketVaultAntiforgery().RequireRateLimiting(AccountRateLimitPolicies.FeedbackSubmitPolicy).WithMetadata(new RequestSizeLimitAttribute(MaximumBodyBytes));
        app.MapPost("/api/support", async (SupportRequest request, HttpContext http, FeedbackService service, CancellationToken ct) =>
        {
            if (!SubmissionEnabled(http)) return Error(503, "feedback-not-enabled");
            return Results.Ok(await service.SubmitSupportAsync(request, ct));
        }).RequirePocketVaultAntiforgery().RequireRateLimiting(AccountRateLimitPolicies.FeedbackSubmitPolicy).WithMetadata(new RequestSizeLimitAttribute(MaximumBodyBytes));
        app.MapPost("/api/feedback/withdraw-consent", async (WithdrawalRequest request, IFeedbackStore store, CancellationToken ct) =>
        {
            var hash = FeedbackService.HashWithdrawalToken(request.WithdrawalToken);
            if (hash is null || request.Id == Guid.Empty) return Error(400, "invalid-withdrawal");
            // A mesma resposta evita confirmar se um identificador privado existe.
            await store.WithdrawAsync(request.Id, hash, ct);
            return Results.Ok(new { withdrawn = true });
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("feedback-withdraw");
        // Recusa do convite (ADR-0098): POST com CSRF a partir da página, nunca um GET (leitores de email abrem ligações). Resposta
        // sempre igual, para não confirmar se um token existe.
        app.MapPost("/api/feedback/invitation/decline", async (DeclineInvitationRequest request, IFeedbackInvitationStore invitations, CancellationToken ct) =>
        {
            if (request.Token is not { Length: 64 } || request.Token.Any(c => !char.IsAsciiHexDigit(c))) return Error(400, "invalid-invitation");
            await invitations.DeclineAsync(request.Token.ToLowerInvariant(), ct);
            return Results.Ok(new { declined = true });
        }).RequirePocketVaultAntiforgery().RequireRateLimiting("feedback-withdraw");
        app.MapGet("/api/testimonials", async (IFeedbackStore store, CancellationToken ct) =>
            Results.Ok(await store.ReadTestimonialsAsync(ct))).RequireRateLimiting("feedback-read");
        MapAdmin(app);
    }

    private static void MapAdmin(WebApplication app)
    {
        var group = app.MapGroup("/api/admin/feedback").WithMetadata(new AdminEndpoint());
        group.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (FeedbackUnavailableException) { return Error(503, "feedback-unavailable"); }
        });
        group.MapGet("", async (HttpContext http, IFeedbackStore store, CancellationToken ct) =>
        {
            var query = ParseQuery(http);
            return query is null ? Error(400, "invalid-filters") : Results.Ok(await store.ReadAsync(query, ct));
        }).RequireAdmin(AdminPermission.CustomerSupportRead);
        group.MapGet("/{id:guid}", async (Guid id, IFeedbackStore store, CancellationToken ct) =>
        {
            var item = await store.FindAsync(id, ct);
            return item is null ? Error(404, "feedback-not-found") : Results.Ok(item);
        }).RequireAdmin(AdminPermission.CustomerSupportRead);
        group.MapPut("/{id:guid}/status", async (Guid id, StatusRequest request, HttpContext http, IFeedbackStore store, CancellationToken ct) =>
        {
            if (request.Status is not ("new" or "reviewing" or "resolved")) return Error(400, "invalid-status");
            return await store.SetStatusAsync(id, request.Status, Mutation(http, "status-" + request.Status), ct)
                ? Results.Ok(new { updated = true }) : Error(404, "feedback-not-found");
        }).RequireAdmin(AdminPermission.CustomerSupportOperate);
        group.MapDelete("/{id:guid}", async (Guid id, [FromBody] ConfirmationRequest request, HttpContext http, IFeedbackStore store, CancellationToken ct) =>
        {
            if (!request.Confirm) return Error(400, "deletion-confirmation-required");
            return await store.DeleteAsync(id, Mutation(http, "delete"), ct) ? Results.Ok(new { deleted = true }) : Error(404, "feedback-not-found");
        }).RequireAdmin(AdminPermission.CustomerSupportOperate, recentMfa: true);
        group.MapPost("/{id:guid}/testimonial", async (Guid id, PublicationRequest request, HttpContext http, IFeedbackStore store, CancellationToken ct) =>
        {
            if (!request.Confirm) return Error(400, "publication-confirmation-required");
            return await store.SetPublishedAsync(id, request.Published, Mutation(http, request.Published ? "publish" : "unpublish"), ct)
                ? Results.Ok(new { updated = true }) : Error(409, "consent-required-or-not-found");
        }).RequireAdmin(AdminPermission.CustomerSupportOperate, recentMfa: true);
        group.MapGet("/statistics", async (HttpContext http, FeedbackAdminService service, CancellationToken ct) =>
        {
            if (!int.TryParse(http.Request.Query["days"].FirstOrDefault() ?? "30", out var days) || days is not (7 or 30 or 90)) return Error(400, "invalid-period");
            var plan = Optional(http, "plan"); var version = Optional(http, "version");
            if (plan is not (null or "free" or "lifetime-local" or "pro-cloud") || version?.Length > 40) return Error(400, "invalid-context");
            var stats = await service.GetStatisticsAsync(days, plan, version, ct);
            return Results.Ok(new
            {
                stats.Days, feedbackTotal = stats.TotalFeedback, evaluationCount = stats.NumberOfEvaluations,
                global = new { average = stats.AverageRating, count = stats.NumberOfRatings }, newFeedback = stats.FeedbackToReview,
                stats.PendingSupport, publishedTestimonials = stats.ApprovedTestimonials, stats.TotalSubmissions,
                recommendation = new { count = stats.RecommendationResponses, score = stats.RecommendationIndex },
                dimensions = stats.Dimensions.Select(d => new { d.Key, d.Average, count = d.Responses }),
                feedbackTimeline = stats.FeedbackTrend.Select(t => new { t.Date, t.Count }),
                satisfactionTimeline = stats.SatisfactionTrend.Select(t => new { t.Date, t.Average, count = t.Responses }),
                ratingDistribution = stats.RatingDistribution.Select(d => new { rating = int.Parse(d.Key, System.Globalization.CultureInfo.InvariantCulture), d.Count }),
                categories = stats.Categories.Select(d => new { category = d.Key, d.Count }),
                supportStatuses = stats.SupportStatuses.Select(d => new { status = d.Key, d.Count }),
                opportunities = stats.Opportunities.Select(d => new { d.Key, d.Average, count = d.Responses, d.Basis }), stats.SampleNotice
            });
        }).RequireAdmin(AdminPermission.CustomerSupportRead);
        group.MapGet("/export", async (HttpContext http, FeedbackAdminService service, CancellationToken ct) =>
        {
            var query = ParseQuery(http);
            if (query is null) return Error(400, "invalid-filters");
            var csv = await service.TryExportCsvAsync(query, ct);
            return csv is null ? Error(400, "export-limit-use-filters")
                : Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", "pocketvault-feedback.csv");
        }).RequireAdmin(AdminPermission.CustomerSupportRead, recentMfa: true);
        group.MapPost("/retention", async (ConfirmationRequest request, HttpContext http, IConfiguration configuration, FeedbackAdminService service, CancellationToken ct) =>
        {
            if (!request.Confirm) return Error(400, "deletion-confirmation-required");
            var result = await service.DeleteExpiredAsync(configuration.GetValue("Feedback:RetentionDays", 365), Mutation(http, "retention-delete"), ct);
            return Results.Ok(new { deleted = result.Deleted, retentionDays = result.RetentionDays, maximumBatch = 1000 });
        }).RequireAdmin(AdminPermission.CustomerSupportOperate, recentMfa: true);
    }

    private static bool SubmissionEnabled(HttpContext http)
    {
        var environment = http.RequestServices.GetRequiredService<IHostEnvironment>();
        return environment.IsDevelopment() || environment.IsEnvironment("Testing") || http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("Feedback:PublicSubmissionEnabled");
    }
    private static FeedbackMutation Mutation(HttpContext http, string action) => new(AdminHttpSecurity.Session(http)!.AdministratorId, action, http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow());
    private static string? Optional(HttpContext http, string key) => string.IsNullOrWhiteSpace(http.Request.Query[key]) ? null : http.Request.Query[key].ToString();
    private static FeedbackQuery? ParseQuery(HttpContext http)
    {
        var q = http.Request.Query;
        if (!int.TryParse(q["offset"].FirstOrDefault() ?? "0", out var offset) || !int.TryParse(q["limit"].FirstOrDefault() ?? "20", out var limit)) return null;
        DateTimeOffset? from = null, to = null;
        if (Optional(http, "from") is { } f) { if (!DateTimeOffset.TryParse(f, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var date)) return null; from = date; }
        if (Optional(http, "to") is { } t) { if (!DateTimeOffset.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var date)) return null; to = date; }
        var query = new FeedbackQuery(Optional(http, "kind"), Optional(http, "category"), Optional(http, "status"), from, to, Optional(http, "search"), offset, limit, Optional(http, "plan"), Optional(http, "version"));
        return FeedbackService.ValidQuery(query) ? query : null;
    }
    private static IResult Error(int status, string code) => Results.Problem(statusCode: status, title: code);
    private sealed record DeclineInvitationRequest(string? Token);
    private sealed record WithdrawalRequest(Guid Id, string WithdrawalToken);
    private sealed record StatusRequest(string Status);
    private sealed record ConfirmationRequest(bool Confirm);
    private sealed record PublicationRequest(bool Published, bool Confirm);
}
