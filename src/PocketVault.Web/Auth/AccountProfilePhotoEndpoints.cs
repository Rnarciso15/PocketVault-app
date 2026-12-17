// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Mvc;
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Auth;

internal static class AccountProfilePhotoEndpoints
{
    private const long MaximumUploadBytes = 2 * 1024 * 1024;
    private const string PhotoWriteScope = PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope;

    public static void MapAccountProfilePhotos(this WebApplication app)
    {
        app.MapGet("/api/account/profile/photo", ReadWebAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        app.MapPut("/api/account/profile/photo", ReplaceWebAsync).RequirePocketVaultAntiforgery()
            .RequireRateLimiting(AccountRateLimitPolicies.ProfilePhotoWritesPolicy).WithMetadata(new RequestSizeLimitAttribute(MaximumUploadBytes));
        app.MapDelete("/api/account/profile/photo", RemoveWebAsync).RequirePocketVaultAntiforgery()
            .RequireRateLimiting(AccountRateLimitPolicies.ProfilePhotoWritesPolicy);

        var desktop = app.MapGroup("/api/account/desktop/profile/photo").WithMetadata(new AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint());
        desktop.MapGet("", ReadDesktopAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        desktop.MapPut("", ReplaceDesktopAsync).RequireRateLimiting(AccountRateLimitPolicies.ProfilePhotoWritesPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaximumUploadBytes));
        desktop.MapDelete("", RemoveDesktopAsync).RequireRateLimiting(AccountRateLimitPolicies.ProfilePhotoWritesPolicy);
    }

    private static Task<IResult> ReadWebAsync(HttpContext context, AccountProfilePhotoService photos, CancellationToken ct) =>
        ReadAsync(context, photos, WebAuthKeys.IsWebCookie(context), ct);

    private static Task<IResult> ReadDesktopAsync(HttpContext context, AccountProfilePhotoService photos, CancellationToken ct) =>
        ReadAsync(context, photos, WebAuthKeys.IsDesktopAccountBearer(context), ct);

    private static async Task<IResult> ReadAsync(HttpContext context, AccountProfilePhotoService photos, bool authenticated, CancellationToken ct)
    {
        PreparePhotoResponse(context);
        if (!authenticated || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId) return Results.Unauthorized();
        try
        {
            var image = await photos.ReadAsync(accountId, ct).ConfigureAwait(false);
            return image is null ? Results.NotFound() : Results.File(image, "image/jpeg", enableRangeProcessing: false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) { return UnexpectedFailure(context, error); }
    }

    private static Task<IResult> ReplaceWebAsync(HttpContext context, AccountProfilePhotoService photos, CancellationToken ct) =>
        ReplaceAsync(context, photos, WebAuthKeys.IsWebCookie(context), desktop: false, ct);

    private static Task<IResult> ReplaceDesktopAsync(HttpContext context, AccountProfilePhotoService photos, CancellationToken ct) =>
        ReplaceAsync(context, photos, WebAuthKeys.IsDesktopAccountBearer(context), desktop: true, ct);

    private static async Task<IResult> ReplaceAsync(HttpContext context, AccountProfilePhotoService photos, bool authenticated, bool desktop, CancellationToken ct)
    {
        PreparePhotoResponse(context);
        if (!authenticated || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId) return Results.Unauthorized();
        if (desktop && !HasPhotoWriteScope(context)) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (context.Request.ContentLength is > MaximumUploadBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        try
        {
            return await photos.ReplaceAsync(accountId, context.Request.Body, ct).ConfigureAwait(false)
                ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (AccountProfilePhotoRejectedException rejected) { return Results.BadRequest(new { error = rejected.Message }); }
        catch (AccountProfilePhotoBusyException busy)
        {
            context.Response.Headers.RetryAfter = "2";
            return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, detail: busy.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) { return UnexpectedFailure(context, error); }
    }

    private static Task<IResult> RemoveWebAsync(HttpContext context, AccountProfilePhotoService photos, CancellationToken ct) =>
        RemoveAsync(context, photos, WebAuthKeys.IsWebCookie(context), desktop: false, ct);

    private static Task<IResult> RemoveDesktopAsync(HttpContext context, AccountProfilePhotoService photos, CancellationToken ct) =>
        RemoveAsync(context, photos, WebAuthKeys.IsDesktopAccountBearer(context), desktop: true, ct);

    private static async Task<IResult> RemoveAsync(HttpContext context, AccountProfilePhotoService photos, bool authenticated, bool desktop, CancellationToken ct)
    {
        PreparePhotoResponse(context);
        if (!authenticated || context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId) return Results.Unauthorized();
        if (desktop && !HasPhotoWriteScope(context)) return Results.StatusCode(StatusCodes.Status403Forbidden);
        try
        {
            await photos.RemoveAsync(accountId, ct).ConfigureAwait(false);
            return Results.NoContent();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) { return UnexpectedFailure(context, error); }
    }

    private static bool HasPhotoWriteScope(HttpContext context) =>
        context.Items[WebAuthKeys.AuthenticatedAccountDeviceSession] is DesktopAccountDeviceSession session && PocketVault.Core.Accounts.DesktopAccountProtocol.AllowsProfilePhotoWrite(session.Scope);

    private static void PreparePhotoResponse(HttpContext context)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    }

    private static IResult UnexpectedFailure(HttpContext context, Exception error)
    {
        context.RequestServices.GetRequiredService<ILogger<AccountProfilePhotoService>>()
            .LogError("Falha inesperada no serviço de fotografia de perfil ({FailureType}).", error.GetType().Name);
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: "Não foi possível concluir a operação da fotografia.");
    }
}
