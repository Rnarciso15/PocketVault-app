// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.Auth;

/// <summary>
/// Prova de email atual da conta, avaliada no máximo UMA vez por pedido HTTP. O middleware de autenticação e a
/// autorização do cofre verificavam-na ambos no mesmo pedido (duas consultas SQL iguais; ver
/// docs/performance/plano-testes-escala-2026-12-16.md). O resultado vive só em <see cref="HttpContext.Items"/>, isto é,
/// só durante o pedido: não há cache entre pedidos, por isso a revogação continua a valer no pedido seguinte.
/// </summary>
internal static class RequestEmailProof
{
    private const string KeyPrefix = "pv.request-email-proof:";

    public static Task<bool> HasCurrentAsync(HttpContext context, Guid accountId, CancellationToken cancellationToken) =>
        HasCurrentAsync(context, accountId, () => context.RequestServices.GetRequiredService<IAccountIdentityStore>()
            .HasCurrentEmailProofAsync(accountId, cancellationToken));

    internal static async Task<bool> HasCurrentAsync(HttpContext context, Guid accountId, Func<Task<bool>> evaluate)
    {
        var key = KeyPrefix + accountId.ToString("N");
        if (context.Items.TryGetValue(key, out var cached) && cached is bool known) return known;
        var result = await evaluate().ConfigureAwait(false);
        context.Items[key] = result;
        return result;
    }
}
