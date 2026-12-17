// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.Auth;

internal static class CloudAccessAuthorization
{
    public static async Task<IResult?> RequireVaultAsync(
        HttpContext context,
        Guid vaultId,
        VaultAuthorizationService authorization,
        CloudEntitlementService entitlements,
        CloudRequestOperation operation,
        CancellationToken cancellationToken)
    {
        if (context.Items[WebAuthKeys.ValidatedExtensionEntryWriter] is true)
        {
            if (operation != CloudRequestOperation.Write
                || context.Items[WebAuthKeys.ValidatedExtensionAccountId] is not Guid extensionAccountId)
                return Results.Unauthorized();
            if (!await HasCurrentEmailProofAsync(context, extensionAccountId, cancellationToken).ConfigureAwait(false))
                return MissingProof(context);
            if (!await authorization.RequiresOwnerAsync(extensionAccountId, vaultId, cancellationToken).ConfigureAwait(false))
                return Results.NotFound();
            return await RequireEntitlementAsync(context, extensionAccountId, CloudCredentialKind.ExtensionEntryWriter,
                operation, entitlements, cancellationToken).ConfigureAwait(false);
        }
        if (context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId)
            return Results.Unauthorized();

        var credential = WebAuthKeys.IsWebCookie(context)
            ? CloudCredentialKind.WebCookie
            : WebAuthKeys.IsDesktopBearer(context)
                ? CloudCredentialKind.DesktopBearer
                : (CloudCredentialKind?)null;
        if (credential is null || !WebAuthKeys.TryGetAccountForVault(context, vaultId, out var scopedAccountId)
            || scopedAccountId != accountId)
            return Results.NotFound();

        if (!await HasCurrentEmailProofAsync(context, accountId, cancellationToken).ConfigureAwait(false))
            return MissingProof(context);

        if (!await authorization.RequiresOwnerAsync(accountId, vaultId, cancellationToken).ConfigureAwait(false))
            return Results.NotFound();

        return await RequireEntitlementAsync(context, accountId, credential.Value, operation, entitlements, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task<IResult?> RequireExtensionVaultAsync(
        HttpContext context,
        Guid vaultId,
        VaultAuthorizationService authorization,
        CloudEntitlementService entitlements,
        CancellationToken cancellationToken)
    {
        if (context.Items[WebAuthKeys.ValidatedExtensionAccountId] is not Guid accountId)
            return Results.Unauthorized();

        if (!await HasCurrentEmailProofAsync(context, accountId, cancellationToken).ConfigureAwait(false))
            return MissingProof(context);

        if (!await authorization.RequiresOwnerAsync(accountId, vaultId, cancellationToken).ConfigureAwait(false))
            return Results.NotFound();

        return await RequireEntitlementAsync(context, accountId, CloudCredentialKind.ExtensionBearer,
            CloudRequestOperation.Read, entitlements, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<IResult?> RequireExtensionAccountAsync(
        HttpContext context,
        VaultAuthorizationService authorization,
        CloudEntitlementService entitlements,
        CancellationToken cancellationToken)
    {
        if (context.Items[WebAuthKeys.ValidatedExtensionAccountId] is not Guid accountId)
            return Results.Unauthorized();

        if (!await HasCurrentEmailProofAsync(context, accountId, cancellationToken).ConfigureAwait(false))
            return MissingProof(context);

        if (!await authorization.RequiresAnyOwnerAsync(accountId, cancellationToken).ConfigureAwait(false))
            return Results.NotFound();

        return await RequireEntitlementAsync(context, accountId, CloudCredentialKind.ExtensionBearer,
            CloudRequestOperation.Read, entitlements, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult?> RequireEntitlementAsync(
        HttpContext context,
        Guid accountId,
        CloudCredentialKind credential,
        CloudRequestOperation operation,
        CloudEntitlementService entitlements,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var evaluation = await entitlements.EvaluateAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (evaluation.Allows(credential, operation))
        {
            context.Items[WebAuthKeys.CloudQuotaBytes] = evaluation.QuotaBytes;
            return null;
        }
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static Task<bool> HasCurrentEmailProofAsync(HttpContext context, Guid accountId, CancellationToken ct) =>
        RequestEmailProof.HasCurrentAsync(context, accountId, ct);

    private static IResult MissingProof(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    public static bool TryGetQuota(HttpContext context, out long quotaBytes)
    {
        quotaBytes = context.Items[WebAuthKeys.CloudQuotaBytes] is long value ? value : 0;
        return quotaBytes > 0;
    }

    public static IResult QuotaExceeded(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    }
}
