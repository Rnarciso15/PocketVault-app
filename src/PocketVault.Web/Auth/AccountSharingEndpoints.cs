// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Mvc;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Sharing;

namespace PocketVault.Web.Auth;

/// <summary>
/// Partilha direta de credenciais e notas entre contas (ADR-0100). Só cookie Web + antiforgery nas escritas. O servidor nunca
/// recebe conteúdo em claro nem chaves de elemento; responde de forma neutra (404) a recursos de outras contas.
/// </summary>
internal static class AccountSharingEndpoints
{
    private const long MaximumBodyBytes = 1_200_000;

    /// <summary>Rotas Web (cookie + antiforgery) e rotas Desktop (bearer da conta com o âmbito de partilha; sem cookies nem antiforgery).</summary>
    public static void MapAccountSharing(this WebApplication app, bool desktopRoutes, Guid initialVaultId)
    {
        MapRoutes(app.MapGroup("/api/account/sharing"), desktop: false);
        if (!desktopRoutes) return;
        var desktop = app.MapGroup("/api/account/desktop/sharing").WithMetadata(new AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint());
        // Versões que não confirmam o cofre nem deixam as notas de fora não enviam este cabeçalho e continuam sem partilha.
        desktop.AddEndpointFilter(async (context, next) =>
            context.HttpContext.Request.Headers["X-PocketVault-Sharing-Client"] == "2" ? await next(context) : Results.NotFound());
        MapRoutes(desktop, desktop: true);
        // O mesmo cofre que a Web abre para a conta (AccountVault).
        desktop.MapGet("/vault", async (HttpContext context, VaultAuthorizationService authorization, CancellationToken ct) =>
            !TryAccount(context, out var account) ? Results.Unauthorized()
                : await authorization.FindOwnedVaultIdAsync(account, initialVaultId, ct).ConfigureAwait(false) is { } vaultId
                    ? Results.Ok(new { vaultId }) : Results.NotFound())
            .RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
    }

    /// <summary>
    /// Partilha desligada: as rotas Desktop continuam a reconhecer o bearer da conta e respondem «não existe». Sem rota, o
    /// bearer era lido como credencial de sincronização, recebia 401 e a aplicação mandava religar a conta sem fim.
    /// </summary>
    public static void MapAccountSharingDisabled(this IEndpointRouteBuilder app) =>
        app.Map("/api/account/desktop/sharing/{**path}", () => Results.NotFound())
            .WithMetadata(new AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint());

    private static RouteHandlerBuilder Guard(this RouteHandlerBuilder builder, bool desktop) => desktop ? builder : builder.RequirePocketVaultAntiforgery();

    private static void MapRoutes(RouteGroupBuilder group, bool desktop)
    {
        group.AddEndpointFilter<QuotaLockUnavailableFilter>();
        // Deteção da funcionalidade (404 quando desligada) e identificador da própria conta, necessário para assinar a identidade no cliente.
        group.MapGet("/me", (HttpContext context) => TryAccount(context, out var id) ? Results.Ok(new { accountId = id }) : Results.Unauthorized()).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapGet("/identity", ReadOwnIdentityAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapPut("/identity", RegisterIdentityAsync).Guard(desktop).RequireRateLimiting(AccountRateLimitPolicies.SharingIdentityPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(4096));
        group.MapGet("/contacts/{accountId:guid}", ReadContactAsync).RequireRateLimiting(AccountRateLimitPolicies.SharingLookupsPolicy);
        group.MapPost("/shares", CreateShareAsync).Guard(desktop).RequireRateLimiting(AccountRateLimitPolicies.SharingCreatePolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaximumBodyBytes));
        group.MapGet("/shares/sent", ListSentAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapGet("/shares/received", ListReceivedAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapDelete("/shares/{shareId:guid}", RevokeAsync).Guard(desktop).RequireRateLimiting(AccountRateLimitPolicies.SharingRevokePolicy);
        group.MapDelete("/shares/received/{shareId:guid}", DeclineAsync).Guard(desktop).RequireRateLimiting(AccountRateLimitPolicies.SharingRespondPolicy);
        group.MapPost("/shares/received/{shareId:guid}/accept", AcceptAsync).Guard(desktop).RequireRateLimiting(AccountRateLimitPolicies.SharingRespondPolicy);
        group.MapGet("/blocks", ListBlocksAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapPut("/blocks/{senderAccountId:guid}", BlockAsync).Guard(desktop).RequireRateLimiting(AccountRateLimitPolicies.SharingRespondPolicy);
        group.MapDelete("/blocks/{senderAccountId:guid}", UnblockAsync).Guard(desktop).RequireRateLimiting(AccountRateLimitPolicies.SharingRespondPolicy);
    }

    private static bool TryAccount(HttpContext context, out Guid accountId)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        // O endpoint decide o esquema aceite: as rotas Desktop só aceitam o bearer da conta com o âmbito de partilha; as Web só o cookie.
        var desktop = context.GetEndpoint()?.Metadata.GetMetadata<AccountAuthenticationMiddleware.DesktopAccountBearerEndpoint>() is not null;
        var allowed = desktop
            ? WebAuthKeys.IsDesktopAccountBearer(context) && context.Items[WebAuthKeys.AuthenticatedAccountDeviceSession] is DesktopAccountDeviceSession session && PocketVault.Core.Accounts.DesktopAccountProtocol.AllowsSharing(session.Scope)
            : WebAuthKeys.IsWebCookie(context);
        if (allowed && context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid id) { accountId = id; return true; }
        accountId = Guid.Empty;
        return false;
    }

    private static async Task<IResult> ReadOwnIdentityAsync(HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : await sharing.FindOwnIdentityAsync(account, ct).ConfigureAwait(false) is { } identity ? Results.Ok(OwnIdentityDto.From(identity)) : Results.NotFound();

    private static async Task<IResult> ReadContactAsync(Guid accountId, HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out _) ? Results.Unauthorized()
            : await sharing.FindIdentityAsync(accountId, ct).ConfigureAwait(false) is { } identity ? Results.Ok(IdentityDto.From(identity)) : Results.NotFound();

    private static async Task<IResult> RegisterIdentityAsync(IdentityRequest? request, HttpContext context, SharingService sharing, CancellationToken ct)
    {
        if (!TryAccount(context, out var account)) return Results.Unauthorized();
        if (request is null || !TryBytes(request.SigningPublicKey, out var signing) || !TryBytes(request.EncapsulationPublicKey, out var encapsulation) || !TryBytes(request.SelfSignature, out var signature) || !TryOptionalBytes(request.WrappedPrivate, out var wrapped))
            return Results.BadRequest(new { error = "invalid-identity" });
        try
        {
            return await sharing.RegisterIdentityAsync(account, signing, encapsulation, request.KeyVersion, signature, wrapped, ct).ConfigureAwait(false) switch
            {
                RegisterIdentityOutcome.Registered => Results.NoContent(),
                RegisterIdentityOutcome.Conflict => Results.Conflict(new { error = "key-version-conflict" }),
                _ => Results.Unauthorized()
            };
        }
        catch (SharingRejectedException rejected) { return Results.BadRequest(new { error = rejected.Message }); }
    }

    private static async Task<IResult> CreateShareAsync(ShareRequest? request, HttpContext context, SharingService sharing, CancellationToken ct)
    {
        if (!TryAccount(context, out var account)) return Results.Unauthorized();
        if (request is null || !TryBytes(request.Enc, out var enc) || !TryBytes(request.WrappedItemKey, out var wrapped) || !TryBytes(request.Nonce, out var nonce)
            || !TryBytes(request.Payload, out var payload) || !TryBytes(request.Signature, out var signature))
            return Results.BadRequest(new { error = "invalid-share" });
        try
        {
            var outcome = await sharing.CreateAsync(account, new CreateShareRequest(request.ShareId, request.RecipientAccountId, request.ItemType, request.ItemVersion,
                request.OwnerKeyVersion, request.RecipientKeyVersion, enc, wrapped, nonce, payload, signature, request.ExpiresUtc), ct).ConfigureAwait(false);
            return outcome switch
            {
                CreateShareOutcome.Created => Results.Created($"/api/account/sharing/shares/{request.ShareId}", null),
                CreateShareOutcome.SentLimitReached => Results.Conflict(new { error = "sent-limit-reached" }),
                CreateShareOutcome.Conflict => Results.Conflict(new { error = "share-conflict" }),
                // Só depende da quota do próprio remetente, nunca do destinatário: não revela nada sobre contas alheias.
                CreateShareOutcome.StorageQuotaExceeded => Results.Json(new { error = "storage-quota-exceeded" }, statusCode: StatusCodes.Status413PayloadTooLarge),
                // Destinatário inexistente, indisponível, com chave desatualizada ou com a caixa cheia: resposta única.
                _ => Results.NotFound(new { error = "recipient-unavailable" })
            };
        }
        catch (SharingRejectedException rejected) { return Results.BadRequest(new { error = rejected.Message }); }
    }

    private static async Task<IResult> ListSentAsync(HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : Results.Ok((await sharing.ListSentAsync(account, ct).ConfigureAwait(false)).Select(SentDto.From));

    private static async Task<IResult> ListReceivedAsync(HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : Results.Ok((await sharing.ListReceivedAsync(account, ct).ConfigureAwait(false)).Select(ReceivedDto.From));

    private static async Task<IResult> RevokeAsync(Guid shareId, HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : await sharing.RevokeAsync(account, shareId, ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> DeclineAsync(Guid shareId, HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : await sharing.DeclineAsync(account, shareId, ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> AcceptAsync(Guid shareId, HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : await sharing.AcceptAsync(account, shareId, ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> ListBlocksAsync(HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : Results.Ok((await sharing.ListBlockedSendersAsync(account, ct).ConfigureAwait(false)).Select(id => new { accountId = id }));

    private static async Task<IResult> BlockAsync(Guid senderAccountId, HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : await sharing.BlockSenderAsync(account, senderAccountId, ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> UnblockAsync(Guid senderAccountId, HttpContext context, SharingService sharing, CancellationToken ct) =>
        !TryAccount(context, out var account) ? Results.Unauthorized()
            : await sharing.UnblockSenderAsync(account, senderAccountId, ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound();

    private static bool TryOptionalBytes(string? value, out byte[]? bytes)
    {
        bytes = null;
        if (value is null) return true;
        if (!TryBytes(value, out var decoded)) return false;
        bytes = decoded;
        return true;
    }

    private static bool TryBytes(string? value, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(value) || value.Length > 1_500_000) return false;
        var buffer = new byte[(value.Length * 3 + 3) / 4];
        if (!Convert.TryFromBase64String(value, buffer, out var written)) return false;
        bytes = buffer.AsSpan(0, written).ToArray();
        return true;
    }

    private sealed record IdentityRequest(string? SigningPublicKey, string? EncapsulationPublicKey, int KeyVersion, string? SelfSignature, string? WrappedPrivate);

    private sealed record ShareRequest(Guid ShareId, Guid RecipientAccountId, byte ItemType, int ItemVersion, int OwnerKeyVersion, int RecipientKeyVersion,
        string? Enc, string? WrappedItemKey, string? Nonce, string? Payload, string? Signature, DateTimeOffset? ExpiresUtc);

    private sealed record IdentityDto(Guid AccountId, string SigningPublicKey, string EncapsulationPublicKey, int KeyVersion, string SelfSignature)
    {
        public static IdentityDto From(SharingIdentity i) => new(i.AccountId, Convert.ToBase64String(i.SigningPublicKey), Convert.ToBase64String(i.EncapsulationPublicKey), i.KeyVersion, Convert.ToBase64String(i.SelfSignature));
    }

    /// <summary>Só devolvido à própria conta: inclui o blob das privadas cifrado no cliente (o servidor nunca o consegue ler).</summary>
    private sealed record OwnIdentityDto(Guid AccountId, string SigningPublicKey, string EncapsulationPublicKey, int KeyVersion, string SelfSignature, string? WrappedPrivate)
    {
        public static OwnIdentityDto From(SharingIdentity i) => new(i.AccountId, Convert.ToBase64String(i.SigningPublicKey), Convert.ToBase64String(i.EncapsulationPublicKey), i.KeyVersion, Convert.ToBase64String(i.SelfSignature),
            i.WrappedPrivate is null ? null : Convert.ToBase64String(i.WrappedPrivate));
    }

    private sealed record SentDto(Guid ShareId, Guid RecipientAccountId, byte ItemType, int ItemVersion, string State, DateTimeOffset CreatedUtc, DateTimeOffset? ExpiresUtc, DateTimeOffset? RevokedUtc, DateTimeOffset? AcceptedUtc)
    {
        public static SentDto From(StoredShare s) => new(s.ShareId, s.RecipientAccountId, s.ItemType, s.ItemVersion, s.State == StoredShareState.Revoked ? "revoked" : s.AcceptedUtc is null ? "pending" : "accepted", s.CreatedUtc, s.ExpiresUtc, s.RevokedUtc, s.AcceptedUtc);
    }

    private sealed record ReceivedDto(Guid ShareId, Guid OwnerAccountId, byte ItemType, int ItemVersion, byte Format, int OwnerKeyVersion, int RecipientKeyVersion,
        string Enc, string WrappedItemKey, string Nonce, string Payload, string Signature, DateTimeOffset CreatedUtc, DateTimeOffset? ExpiresUtc, DateTimeOffset? AcceptedUtc)
    {
        public static ReceivedDto From(StoredShare s) => new(s.ShareId, s.OwnerAccountId, s.ItemType, s.ItemVersion, s.Format, s.OwnerKeyVersion, s.RecipientKeyVersion,
            Convert.ToBase64String(s.Enc), Convert.ToBase64String(s.WrappedItemKey), Convert.ToBase64String(s.Nonce), Convert.ToBase64String(s.Payload), Convert.ToBase64String(s.Signature), s.CreatedUtc, s.ExpiresUtc, s.AcceptedUtc);
    }
}
