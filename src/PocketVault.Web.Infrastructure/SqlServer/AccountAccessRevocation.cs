// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Revogação de todo o acesso de uma conta numa única transação do chamador (reposição/alteração de password, alteração de
/// email, upgrade de conta legada, nova inscrição TOTP com sessão): sessões Web, dispositivos e clientes Desktop,
/// concessões/códigos/tokens da extensão, tokens de email pendentes e desafios. Avança a época de revogação
/// (<c>accounts.auth_revoked_utc</c>, relógio do servidor), que invalida cerimónias de passkey anteriores. Não toca no cofre
/// nem em chaves (ADR-0064). O chamador abre a transação e já detém o lock da linha da conta.
/// </summary>
internal static class AccountAccessRevocation
{
    internal static async Task RevokeAsync(AuthDbContext db, Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        await db.Accounts.Where(x => x.AccountId == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.AuthRevokedUtc, x => (DateTimeOffset?)DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
        await db.EmailTokens.Where(x => x.AccountId == accountId && x.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.WebSessions.Where(x => x.AccountId == accountId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.AccountDevices.Where(x => x.AccountId == accountId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.DesktopClients.Where(x => x.AccountId == accountId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.AccountDeviceCodes.Where(x => x.AccountId == accountId && x.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.ExtensionTokens.Where(x => x.RevokedUtc == null && db.ExtensionGrants.Any(g => g.GrantId == x.GrantId && g.AccountId == accountId))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.ExtensionCodes.Where(x => x.ConsumedUtc == null && db.ExtensionGrants.Any(g => g.GrantId == x.GrantId && g.AccountId == accountId))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.ExtensionGrants.Where(x => x.AccountId == accountId && x.RevokedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.ExtensionTransactions.Where(x => x.AccountId == accountId && x.ConsumedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now), ct).ConfigureAwait(false);
        await db.LoginChallenges.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.PasskeyChallenges.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }
}
