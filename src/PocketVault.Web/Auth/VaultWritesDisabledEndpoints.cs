// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.EncryptedReplica;

namespace PocketVault.Web.Auth;

/// <summary>What answers the vault's write-side routes while <c>Vault:WritesEnabled</c> is off.</summary>
/// <remarks>
/// Unmapped paths fall through to ASP.NET's routing 404, which is indistinguishable from the 404
/// <see cref="EncryptedVaultRecordEndpoints"/> returns when the caller does not own the vault; the browser's transport
/// client treats that 404 as "the account session is invalid" and signs the owner out. This fallback matches the same
/// route shapes and returns 503 ("feature not available") for an authenticated account, and 401 for a caller with no
/// session, so it leaks no more than unmapped paths would. Registered only where the real routes are not.
/// </remarks>
internal static class VaultWritesDisabledEndpoints
{
    public static void MapVaultWritesDisabled(this WebApplication app)
    {
        app.MapGet("/api/vaults/{vaultId:guid}/changes", Respond);
        app.Map("/api/vaults/{vaultId:guid}/records/{**rest}", Respond);
        app.Map("/api/vaults/{vaultId:guid}/documents/{**rest}", Respond);
    }

    internal static IResult Respond(HttpContext context) =>
        context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid
            ? EncryptedReplicaHttp.Unavailable()
            : Results.Unauthorized();
}
