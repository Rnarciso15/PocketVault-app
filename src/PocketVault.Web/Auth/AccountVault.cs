// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Auth;

internal static class AccountVault
{
    /// <summary>O cofre da conta autenticada nas rotas sem identificador; sem cofre próprio, o configurado (que a autorização recusa).</summary>
    public static async Task<Guid> ResolveAsync(HttpContext context, Guid configuredVaultId, VaultAuthorizationService authorization, CancellationToken ct) =>
        context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid accountId
            ? await authorization.FindOwnedVaultIdAsync(accountId, configuredVaultId, ct).ConfigureAwait(false) ?? configuredVaultId
            : configuredVaultId;
}
