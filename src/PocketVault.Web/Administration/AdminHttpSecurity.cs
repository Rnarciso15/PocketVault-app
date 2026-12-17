// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.Administration;

internal sealed record AdminEndpoint;

internal static class AdminHttpSecurity
{
    internal const string Cookie = "__Host-PocketVault-Admin";
    internal const string SessionKey = "PocketVault.AdminSession";
    internal const int MaximumPayloadBytes = 1024 * 1024;
    internal static CookieOptions CookieOptions() => new() { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true };

    internal static void AddAdminRateLimits(this RateLimiterOptions options)
    {
        options.OnRejected = async (rejection, cancellationToken) =>
        {
            // Retry-After para qualquer 429 (cliente legítimo sabe quando voltar); vem do limiter que rejeitou, não do corpo.
            if (rejection.Lease.TryGetMetadata(System.Threading.RateLimiting.MetadataName.RetryAfter, out var retryAfter) && retryAfter > TimeSpan.Zero)
                rejection.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (rejection.HttpContext.GetEndpoint()?.Metadata.GetMetadata<AdminEndpoint>() is not null)
                await AdminHttpDenialAudit.RecordAsync(rejection.HttpContext, AdminHttpDenialEvent.RateLimited);
        };
        options.AddPolicy("admin-auth", context => RateLimitPartition.GetFixedWindowLimiter(
            PocketVault.Web.Auth.ClientOrigin.Key(context), _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        // Diagnósticos que varrem tabelas inteiras (reconciliação do armazenamento): bem abaixo do limite geral da API.
        options.AddPolicy("admin-diagnostics", context => RateLimitPartition.GetFixedWindowLimiter(
            PocketVault.Web.Auth.ClientOrigin.Key(context), _ => new() { PermitLimit = 6, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        options.AddPolicy("admin-api", context => RateLimitPartition.GetFixedWindowLimiter(
            PocketVault.Web.Auth.ClientOrigin.Key(context),
            _ => new() { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    }

    internal static IApplicationBuilder UseAdminHttpBoundary(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var page = context.Request.Path.StartsWithSegments("/admin");
        if (!page && !context.Request.Path.StartsWithSegments("/api/admin")) { await next(); return; }
        context.Response.Headers.CacheControl = "no-store";
        if (page)
        {
            if (!IsHttpsAllowed(context)) { await Error(400, "https-required").ExecuteAsync(context); return; }
            await next(); return;
        }
        // A boundary applies only to an endpoint explicitly marked as administrative. Unknown paths and
        // unmatched methods continue through routing without resolving credentials or writing an audit row.
        if (context.GetEndpoint()?.Metadata.GetMetadata<AdminEndpoint>() is null) { await next(); return; }
        try
        {
            if (!IsHttpsAllowed(context))
            {
                await AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.HttpsRejected);
                await Error(400, "https-required").ExecuteAsync(context); return;
            }
            // O HTML anónimo não contém dados: a API continua a ser a única fronteira de identidade.
            if (context.Request.Headers.ContainsKey("Authorization") || context.Request.Cookies.ContainsKey("__Host-PocketVault-Session"))
            {
                await AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.CustomerCredentialsRejected);
                await Error(401, "admin-authentication-required").ExecuteAsync(context); return;
            }

            // Limite real também para transferências chunked, antes do binding JSON.
            if (!HttpMethods.IsGet(context.Request.Method))
            {
                var maximum = context.Request.Path.StartsWithSegments("/api/admin/auth") ? 4096 : MaximumPayloadBytes;
                if (context.Request.ContentLength > maximum)
                {
                    await AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.PayloadTooLarge);
                    await Error(400, "payload-too-large").ExecuteAsync(context); return;
                }
                // Nunca deixar credenciais transitarem por ficheiros temporários de buffering.
                context.Request.EnableBuffering(maximum + 1, maximum + 1);
                var buffer = new byte[8192];
                try
                {
                    var total = 0; int read;
                    while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
                    {
                        total += read;
                        if (total > maximum)
                        {
                            await AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.PayloadTooLarge);
                            await Error(400, "payload-too-large").ExecuteAsync(context); return;
                        }
                    }
                    context.Request.Body.Position = 0;
                }
                finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer); }
            }
            if (context.Request.Cookies.TryGetValue(Cookie, out var token))
            {
                if (!ValidToken(token))
                {
                    await AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.AuthenticationRequired);
                    await Error(401, "admin-authentication-required").ExecuteAsync(context); return;
                }
                var store = context.RequestServices.GetRequiredService<IAdminIdentityStore>();
                var session = await store.ResolveAsync(token, context.RequestAborted);
                if (session is not null) context.Items[SessionKey] = session;
            }
            await next();
            // O binder Minimal API assinala 400 sem iniciar a resposta quando não consegue ligar
            // parâmetros/query/JSON. Os 400 semânticos dos endpoints usam ProblemDetails com corpo.
            if (context.Response.StatusCode == StatusCodes.Status400BadRequest && !context.Response.HasStarted)
                await AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.MalformedRequest);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (AdminIdentityUnavailableException) { await Error(503, "administration-unavailable").ExecuteAsync(context); }
        catch (BadHttpRequestException) { await AuditMalformedIfAdminAsync(context); await Error(400, "invalid-request").ExecuteAsync(context); }
        catch (System.Text.Json.JsonException) { await AuditMalformedIfAdminAsync(context); await Error(400, "invalid-request").ExecuteAsync(context); }
        catch (ArgumentException) { await AuditMalformedIfAdminAsync(context); await Error(400, "invalid-request").ExecuteAsync(context); }
        catch (OverflowException) { await AuditMalformedIfAdminAsync(context); await Error(400, "invalid-request").ExecuteAsync(context); }
        catch (IOException) { await AuditMalformedIfAdminAsync(context); await Error(400, "invalid-request").ExecuteAsync(context); }
        catch (Exception)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PocketVault.AdminHttp")
                .LogError(new EventId(4401, "AdminRequestFailed"), "Administrative request failed. Trace {Trace}", context.TraceIdentifier);
            await Error(500, "administration-error").ExecuteAsync(context);
        }
    });

    internal static IApplicationBuilder UseAdminHttpsBoundary(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var page = context.Request.Path.StartsWithSegments("/admin");
        var api = context.Request.Path.StartsWithSegments("/api/admin");
        if (!page && !api) { await next(); return; }
        if (page)
        {
            if (!IsHttpsAllowed(context)) { context.Response.Headers.CacheControl = "no-store"; await Error(400, "https-required").ExecuteAsync(context); return; }
            await next(); return;
        }
        if (context.GetEndpoint()?.Metadata.GetMetadata<AdminEndpoint>() is null || IsHttpsAllowed(context))
        { await next(); return; }
        context.Response.Headers.CacheControl = "no-store";
        await AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.HttpsRejected);
        await Error(400, "https-required").ExecuteAsync(context);
    });

    private static bool IsHttpsAllowed(HttpContext context)
    {
        var environment = context.RequestServices.GetRequiredService<IHostEnvironment>();
        return context.Request.IsHttps || environment.IsDevelopment() && context.Connection.RemoteIpAddress is { } remote
            && System.Net.IPAddress.IsLoopback(remote) && context.Request.Host.Host is "localhost" or "127.0.0.1" or "::1";
    }

    private static Task AuditMalformedIfAdminAsync(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<AdminEndpoint>() is not null
            ? AdminHttpDenialAudit.RecordAsync(context, AdminHttpDenialEvent.MalformedRequest)
            : Task.CompletedTask;

    internal static IResult Error(int status, string code) => Results.Problem(statusCode: status, title: code);
    internal static AdminSession? Session(HttpContext context) => context.Items[SessionKey] as AdminSession;
    private static bool ValidToken(string token)
    {
        if (token.Length != 43 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) return false;
        try { return WebEncoders.Base64UrlDecode(token).Length == 32; } catch (FormatException) { return false; }
    }
    internal static RouteHandlerBuilder RequireAdmin(this RouteHandlerBuilder route, AdminPermission permission, bool recentMfa = false) =>
        route.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var session = Session(http);
            if (session is null) { await AdminHttpDenialAudit.RecordAsync(http, AdminHttpDenialEvent.AuthenticationRequired); return Error(401, "admin-authentication-required"); }
            if ((session.Permissions & permission) != permission)
            { await AdminHttpDenialAudit.RecordAsync(http, AdminHttpDenialEvent.PermissionDenied, session.AdministratorId); return Error(403, "admin-permission-required"); }
            var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            if (recentMfa && !session.HasRecentMfa(now))
            { await AdminHttpDenialAudit.RecordAsync(http, AdminHttpDenialEvent.RecentMfaRequired, session.AdministratorId); return Error(403, "recent-mfa-required"); }
            if (!HttpMethods.IsGet(http.Request.Method))
            {
                try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
                catch (AntiforgeryValidationException)
                { await AdminHttpDenialAudit.RecordAsync(http, AdminHttpDenialEvent.CsrfRejected, session.AdministratorId); return Error(400, "invalid-csrf"); }
            }
            return await next(context);
        }).RequireRateLimiting("admin-api");
}
