// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Antiforgery;
using PocketVault.Web.Administration;
using PocketVault.Web.Application.Administration;

namespace PocketVault.Web.Auth;

internal static class AntiforgeryRouteBuilderExtensions
{
    public static RouteHandlerBuilder RequireWebCookieAntiforgery(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            if (!WebAuthKeys.IsWebCookie(context.HttpContext)) return Results.Unauthorized();
            return await next(context);
        }).RequirePocketVaultAntiforgery();

    public static RouteHandlerBuilder RequirePocketVaultAntiforgery(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
            try { await antiforgery.ValidateRequestAsync(context.HttpContext); }
            catch (AntiforgeryValidationException)
            {
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<AdminEndpoint>() is not null)
                    await AdminHttpDenialAudit.RecordAsync(context.HttpContext, AdminHttpDenialEvent.CsrfRejected);
                return Results.BadRequest();
            }
            return await next(context);
        });

    /// <summary>
    /// Cookie Web: anti-forgery obrigatório. Token de dispositivo da conta (já validado pelo middleware, que recusa cookie e
    /// Authorization juntos): dispensa-o, porque o bearer não é uma credencial ambiente que o browser anexe sozinho.
    /// </summary>
    public static RouteHandlerBuilder RequireWebAntiforgeryOrDesktopAccountBearer(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            if (WebAuthKeys.IsDesktopAccountBearer(context.HttpContext)) return await next(context);
            if (!WebAuthKeys.IsWebCookie(context.HttpContext)) return Results.Unauthorized();
            var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
            try { await antiforgery.ValidateRequestAsync(context.HttpContext); }
            catch (AntiforgeryValidationException) { return Results.BadRequest(); }
            return await next(context);
        });

    /// <summary>
    /// Mutations partilhadas pelo browser e pelo Desktop: o cookie continua a exigir antiforgery;
    /// bearer só o dispensa depois de ter sido validado pelo middleware.
    /// </summary>
    public static RouteHandlerBuilder RequireWebAntiforgeryOrDesktopBearer(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            if (WebAuthKeys.IsDesktopBearer(context.HttpContext)) return await next(context);
            if (context.HttpContext.Items[WebAuthKeys.ValidatedExtensionEntryWriter] is true) return await next(context);
            var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
            try { await antiforgery.ValidateRequestAsync(context.HttpContext); }
            catch (AntiforgeryValidationException) { return Results.BadRequest(); }
            return await next(context);
        });
}
