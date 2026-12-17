// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Auth;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.EncryptedReplica;

internal static class ReadOnlyReplicaEndpoints
{
    public static void MapReadOnlyReplica(this WebApplication app, Guid configuredVaultId)
    {
        app.MapGet("/api/vaults/{vaultId:guid}/replica", ReadRequestedReplicaAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        app.MapGet("/api/vault/replica", (HttpContext context, IEncryptedVaultSnapshotReader reader,
            VaultAuthorizationService authorization, CloudEntitlementService entitlements, ReplicaReadGate gate, CancellationToken ct) =>
            ReadAuthorizedReplicaAsync(context, configuredVaultId, reader, authorization, entitlements, gate, ct, ownVault: true)).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
    }

    private static Task<IResult> ReadRequestedReplicaAsync(Guid vaultId, HttpContext context,
        IEncryptedVaultSnapshotReader reader, VaultAuthorizationService authorization, CloudEntitlementService entitlements,
        ReplicaReadGate gate, CancellationToken ct) =>
        ReadAuthorizedReplicaAsync(context, vaultId, reader, authorization, entitlements, gate, ct);

    private static async Task<IResult> ReadAuthorizedReplicaAsync(HttpContext context, Guid vaultId,
        IEncryptedVaultSnapshotReader reader, VaultAuthorizationService authorization, CloudEntitlementService entitlements,
        ReplicaReadGate gate, CancellationToken ct, bool ownVault = false)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebAuthKeys.IsWebCookie(context)) return Results.Unauthorized();
        if (ownVault) vaultId = await AccountVault.ResolveAsync(context, vaultId, authorization, ct);
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Read, ct);
        if (denial is not null) return denial;
        // Depois da autorização (um anónimo nunca ocupa uma vaga) e antes de ler: o limite protege a memória do processo (I4).
        if (!gate.TryEnter()) return EncryptedReplicaHttp.Busy(context);
        try
        {
            var snapshot = await reader.ReadSnapshotAsync(vaultId, ct);
            if (snapshot.Header.VaultId != vaultId) return Results.NotFound();
            if (snapshot.LastModifiedUtc is { } modified) context.Response.GetTypedHeaders().LastModified = modified;
            // A resposta serializa-se aqui, ainda com a vaga ocupada: é a serialização (JSON do cofre inteiro) que pesa na memória.
            await context.Response.WriteAsJsonAsync(EncryptedReplicaDocument.ToSnapshotResponse(snapshot), ct);
            return Results.Empty;
        }
        catch (EncryptedVaultReplicaTooLargeException tooLarge) { return EncryptedReplicaHttp.TooLarge(tooLarge.Header); }
        catch (EncryptedVaultReplicaUnavailableException) { return EncryptedReplicaHttp.Unavailable(); }
        finally { gate.Exit(); }
    }

}
