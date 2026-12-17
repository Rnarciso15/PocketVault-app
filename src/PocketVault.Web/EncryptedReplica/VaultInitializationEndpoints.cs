// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Mvc;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Auth;
using PocketVault.Web.Hosting;

namespace PocketVault.Web.EncryptedReplica;

internal static class VaultInitializationEndpoints
{
    public static void MapVaultInitialization(this WebApplication app, Guid configuredVaultId, bool readsFromStore)
    {
        app.MapGet("/api/vaults/{vaultId:guid}/initialize", (Guid vaultId, HttpContext context,
            VaultAuthorizationService authorization, CloudEntitlementService entitlements, IVaultHeaderStore store, CancellationToken ct) =>
            CheckInitializationAsync(vaultId, context, authorization, entitlements, store, readsFromStore, ct))
            .RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        app.MapPost("/api/vaults/{vaultId:guid}/initialize", (Guid vaultId,
            [FromBody] VaultHeaderInitializationRequest request, HttpContext context,
            VaultAuthorizationService authorization, CloudEntitlementService entitlements, IVaultHeaderStore store, VaultWritesGate writes, CancellationToken ct) =>
            InitializeAsync(vaultId, request, context, authorization, entitlements, store, readsFromStore, writes, ct))
            .RequirePocketVaultAntiforgery().RequireRateLimiting("auth")
            .WithMetadata(new RequestSizeLimitAttribute(16_384));

        app.MapGet("/api/vault/initialize", (HttpContext context, VaultAuthorizationService authorization,
            CloudEntitlementService entitlements, IVaultHeaderStore store, CancellationToken ct) =>
            CheckInitializationAsync(configuredVaultId, context, authorization, entitlements, store, readsFromStore, ct, ownVault: true))
            .RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        app.MapPost("/api/vault/initialize", ([FromBody] VaultHeaderInitializationRequest request, HttpContext context,
            VaultAuthorizationService authorization, CloudEntitlementService entitlements, IVaultHeaderStore store, VaultWritesGate writes, CancellationToken ct) =>
            InitializeAsync(configuredVaultId, request, context, authorization, entitlements, store, readsFromStore, writes, ct, ownVault: true))
            .RequirePocketVaultAntiforgery().RequireRateLimiting("auth")
            .WithMetadata(new RequestSizeLimitAttribute(16_384));
    }

    private static async Task<IResult> CheckInitializationAsync(Guid vaultId, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IVaultHeaderStore store,
        bool readsFromStore, CancellationToken ct, bool ownVault = false)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebAuthKeys.IsWebCookie(context)) return Results.Unauthorized();
        if (ownVault) vaultId = await AccountVault.ResolveAsync(context, vaultId, authorization, ct);
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId,
            authorization, entitlements, CloudRequestOperation.Read, ct);
        if (denial is not null) return denial;
        if (!readsFromStore || await store.GetAsync(vaultId, ct) is not null) return Results.Conflict();
        return Results.Json(new { vaultId = vaultId.ToString("D"), canInitialize = true });
    }

    private static async Task<IResult> InitializeAsync(Guid selectedVaultId, VaultHeaderInitializationRequest request,
        HttpContext context, VaultAuthorizationService authorization, CloudEntitlementService entitlements,
        IVaultHeaderStore store, bool readsFromStore, VaultWritesGate writes, CancellationToken ct, bool ownVault = false)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!WebAuthKeys.IsWebCookie(context)) return Results.Unauthorized();
        if (ownVault) selectedVaultId = await AccountVault.ResolveAsync(context, selectedVaultId, authorization, ct);
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, selectedVaultId,
            authorization, entitlements, CloudRequestOperation.Write, ct);
        if (denial is not null) return denial;
        // Production fica só de leitura até Vault:WritesEnabled (ADR-0036): o cabeçalho do cofre também é escrita, e a rota
        // está sempre mapeada. Com o direito Cloud real (ADR-0097) uma subscrição ativa não contorna o gate de backup.
        if (!writes.Enabled) return EncryptedReplicaHttp.Unavailable();
        if (!TryDecodeIdentifier(request.VaultId, out var vaultId) || vaultId != selectedVaultId
            || !TryDecodeIdentifier(request.VaultKeyId, out var keyId)
            || !TryDecode(request.Salt, 16, 16, out var salt)
            || !TryDecode(request.WrappedVaultKey, 126, 126, out var wrapped)
            || request.FormatVersion != 2 || request.SchemaVersion != 1 || request.KdfAlgorithm != 1
            || request.KdfMemoryKiB != 262_144 || request.KdfIterations != 3 || request.KdfParallelism != 4)
            return Results.BadRequest();
        if (!readsFromStore) return Results.Conflict();

        var header = new EncryptedVaultHeader(request.FormatVersion, request.SchemaVersion, vaultId,
            request.KdfAlgorithm, request.KdfMemoryKiB, request.KdfIterations, request.KdfParallelism,
            salt, keyId, wrapped);
        var outcome = await store.InitializeAsync(header, ct);
        return outcome switch
        {
            VaultHeaderImportOutcome.Created => Results.Created($"/api/vaults/{vaultId:D}/replica", null),
            VaultHeaderImportOutcome.AlreadyPresent => Results.NoContent(),
            _ => Results.Conflict()
        };
    }

    private static bool TryDecodeIdentifier(string? value, out Guid identifier)
    {
        identifier = Guid.Empty;
        if (!TryDecode(value, 16, 16, out var bytes) || bytes.All(item => item == 0)) return false;
        identifier = new Guid(bytes, bigEndian: true);
        return identifier != Guid.Empty;
    }

    private static bool TryDecode(string? value, int minimum, int maximum, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(value) || value.Length % 4 == 1
            || value.Any(character => !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            return false;
        try
        {
            bytes = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/')
                + new string('=', (4 - value.Length % 4) % 4));
            return bytes.Length >= minimum && bytes.Length <= maximum
                && Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') == value;
        }
        catch (FormatException) { return false; }
    }
}

internal sealed record VaultHeaderInitializationRequest(
    byte FormatVersion, uint SchemaVersion, string? VaultId, byte KdfAlgorithm,
    int KdfMemoryKiB, int KdfIterations, int KdfParallelism, string? Salt,
    string? VaultKeyId, string? WrappedVaultKey);
