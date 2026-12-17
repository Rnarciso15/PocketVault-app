// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Documents;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Auth;

/// <summary>
/// The bytes of a document's content (ADR-0036, F7): begin an upload, write one block at a time, commit once
/// every block is there, read a committed block back. The metadata record that names a document — its title,
/// kind, and which content it points at — is a "documents" record on <see cref="EncryptedVaultRecordEndpoints"/>
/// instead; this group never touches that table, and that group never touches a block.
/// </summary>
internal static class VaultDocumentContentEndpoints
{
    public static void MapVaultDocumentContents(this WebApplication app)
    {
        var group = app.MapGroup("/api/vaults/{vaultId:guid}/documents/{contentId:guid}");
        group.AddEndpointFilter<QuotaLockUnavailableFilter>();

        group.MapPost("", BeginAsync).RequireWebAntiforgeryOrDesktopBearer().RequireRateLimiting(EncryptedVaultRecordEndpoints.WritesRateLimiterPolicy);
        // A chunk's own bytes already make a repeated write safe (identical bytes replay as AlreadyPresent,
        // different bytes are a 409) — the same guarantee Idempotency-Key exists to give the other routes, so
        // requiring one here too would only duplicate a check the content already answers for itself.
        group.MapPut("/chunks/{index:int}", PutChunkAsync).RequireWebAntiforgeryOrDesktopBearer().RequireRateLimiting(EncryptedVaultRecordEndpoints.WritesRateLimiterPolicy);
        group.MapPost("/commit", CommitAsync).RequireWebAntiforgeryOrDesktopBearer().RequireRateLimiting(EncryptedVaultRecordEndpoints.WritesRateLimiterPolicy);
        group.MapGet("/chunks/{index:int}", GetChunkAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapGet("", GetMetadataAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapDelete("", AbortAsync).RequireWebAntiforgeryOrDesktopBearer().RequireRateLimiting(EncryptedVaultRecordEndpoints.WritesRateLimiterPolicy);
    }

    /// <summary>What a downloader needs before it can read a single block: how many there are, and the
    /// encrypted header that carries the content key's salt and the plaintext's own SHA-256. Only a
    /// committed content answers with its header; one still uploading has no header yet to give out.</summary>
    private static IResult UploadsPaused(HttpContext context)
    {
        context.Response.Headers.RetryAfter = "600";
        return Results.Json(new { error = "uploads-paused" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> GetMetadataAsync(Guid vaultId, Guid contentId, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IDocumentContentsStore contents, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Read, cancellationToken);
        if (denial is not null) return denial;
        if (contentId == Guid.Empty) return Results.BadRequest();

        var row = await contents.GetAsync(vaultId, contentId, cancellationToken);
        if (row is null) return Results.NotFound();
        return Results.Json(new MetadataResponse(
            row.State switch
            {
                DocumentContentState.Uploading => "uploading",
                DocumentContentState.Committed => "committed",
                _ => "aborted"
            },
            row.TotalChunks, row.TotalContentBytes,
            row.Header is { } header ? ToBase64Url(header) : null));
    }

    private static async Task<IResult> BeginAsync(Guid vaultId, Guid contentId, BeginRequest request, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IDocumentContentsStore contents, IVaultDocumentContentStore blocks,
        IIdempotencyStore idempotency, ICloudQuotaReservationStore quota, IDocumentUploadCoordinator coordinator, IBetaAccessGate betaGate,
        CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Write, cancellationToken);
        if (denial is not null) return denial;
        if (!await betaGate.UploadsOpenAsync(cancellationToken)) return UploadsPaused(context);
        if (contentId == Guid.Empty || request.TotalChunks is < 1 or > DocumentContentLimits.MaximumChunks
            || request.TotalContentBytes is < 1 or > DocumentPolicy.MaximumBytes
            || !DocumentContentLimits.HasExpectedChunkCount(request.TotalChunks, request.TotalContentBytes))
            return Results.BadRequest();
        if (IdempotencyGate.ReadKey(context) is not { } key) return MissingIdempotencyKey();
        if (context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
            || !CloudAccessAuthorization.TryGetQuota(context, out var quotaBytes)) return CloudAccessAuthorization.QuotaExceeded(context);

        var descriptor = $"POST {vaultId:D}/documents/{contentId:D}\n{request.TotalChunks}\n{request.TotalContentBytes}";
        return await IdempotencyGate.ExecuteAsync(idempotency, vaultId, key, descriptor, async ct =>
        {
            await using var uploadLock = await coordinator.AcquireAsync(vaultId, contentId, ct);
            var reservationBytes = DocumentContentLimits.ExpectedCiphertextBytes(request.TotalContentBytes, request.TotalChunks);
            if (!await quota.TryReserveAsync(accountId, vaultId, contentId, reservationBytes, quotaBytes,
                    CloudQuotaReservationPolicy.UploadLifetime, ct)) return new IdempotentOutcome(StatusCodes.Status413PayloadTooLarge);
            DocumentContentBeginOutcome outcome;
            try
            {
                var begin = await quota.ExecuteWithActiveUploadReservationAsync(accountId, vaultId, contentId,
                    token => contents.BeginAsync(vaultId, contentId, request.TotalChunks, request.TotalContentBytes, token), ct);
                if (!begin.HasActiveReservation) return new IdempotentOutcome(StatusCodes.Status413PayloadTooLarge);
                outcome = begin.Result ?? throw new InvalidOperationException("The upload metadata transaction returned no outcome.");
                if (outcome == DocumentContentBeginOutcome.Conflict)
                {
                    await quota.ReleaseAsync(accountId, vaultId, contentId, CancellationToken.None);
                    return new IdempotentOutcome(StatusCodes.Status409Conflict);
                }
                await uploadLock.EnsureHeldAsync(ct);
                await blocks.BeginAsync(vaultId, contentId, ct);
            }
            catch
            {
                try
                {
                    // Se o início falhou depois de criar a linha, deixa o upload e a reserva
                    // conservadores para retry ou cleanup. Nunca aborta com uma leitura antiga:
                    // outra instância pode ter confirmado desde então.
                    await blocks.DeleteIfAsync(vaultId, contentId, async token =>
                    {
                        var state = await contents.GetAsync(vaultId, contentId, token);
                        return state is null or { State: DocumentContentState.Aborted };
                    }, CancellationToken.None);
                }
                catch (Exception) { }
                try
                {
                    // Reserva sem linha de conteúdo: o início falhou (deadlock, timeout) antes de a linha existir, por isso não há
                    // upload a retomar e a quota ficaria presa até UploadLifetime (24 h). Liberta-se aqui; um novo begin volta a
                    // reservar. Com a linha criada (Uploading), a reserva é do upload e fica para retry ou limpeza. O lock do
                    // upload ainda é nosso, logo nenhum outro begin deste conteúdo pode ter criado a linha entretanto.
                    if (await contents.GetAsync(vaultId, contentId, CancellationToken.None) is null)
                        await quota.ReleaseAsync(accountId, vaultId, contentId, CancellationToken.None);
                }
                catch (Exception) { }
                throw;
            }
            return new IdempotentOutcome(outcome == DocumentContentBeginOutcome.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }, cancellationToken);
    }

    private static async Task<IResult> PutChunkAsync(Guid vaultId, Guid contentId, int index, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IDocumentContentsStore contents, IVaultDocumentContentStore blocks,
        ICloudQuotaReservationStore quota, IDocumentUploadCoordinator coordinator, IBetaAccessGate betaGate, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Write, cancellationToken);
        if (denial is not null) return denial;
        if (!await betaGate.UploadsOpenAsync(cancellationToken)) return UploadsPaused(context);
        if (contentId == Guid.Empty || index < 0) return Results.BadRequest();

        if (context.Request.ContentLength is not { } length
            || length < DocumentContentLimits.MinimumChunkBytes || length > DocumentContentLimits.MaximumChunkBytes
            || length > int.MaxValue)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        var chunk = new byte[(int)length];
        await context.Request.Body.ReadExactlyAsync(chunk, cancellationToken);
        try
        {
            await using var uploadLock = await coordinator.AcquireAsync(vaultId, contentId, cancellationToken);
            var row = await contents.GetAsync(vaultId, contentId, cancellationToken);
            if (row is not { State: DocumentContentState.Uploading }) return Results.NotFound();
            if (!DocumentContentLimits.TryGetExpectedChunkCiphertextBytes(row.TotalContentBytes, row.TotalChunks, index, out var expectedBytes)
                || expectedBytes != chunk.LongLength)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            if (context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
                || !CloudAccessAuthorization.TryGetQuota(context, out var quotaBytes)) return CloudAccessAuthorization.QuotaExceeded(context);
            if (!await quota.RenewAsync(accountId, vaultId, contentId, quotaBytes,
                    CloudQuotaReservationPolicy.UploadLifetime, cancellationToken))
                return CloudAccessAuthorization.QuotaExceeded(context);

            await uploadLock.EnsureHeldAsync(cancellationToken);
            var outcome = await blocks.WriteChunkAsync(vaultId, contentId, index, chunk, cancellationToken,
                async token => (await contents.GetAsync(vaultId, contentId, token).ConfigureAwait(false)) is { State: DocumentContentState.Uploading });
            await contents.TouchAsync(vaultId, contentId, cancellationToken);
            return Results.StatusCode(outcome == ChunkWriteOutcome.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }
        catch (DocumentContentConflictException)
        {
            return Results.Conflict(new { error = "chunk-conflict" });
        }
        catch (DocumentContentInvalidException)
        {
            return Results.BadRequest();
        }
    }

    private static async Task<IResult> CommitAsync(Guid vaultId, Guid contentId, CommitRequest request, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IDocumentContentsStore contents, IVaultDocumentContentStore blocks,
        IIdempotencyStore idempotency, ICloudQuotaReservationStore quota, IDocumentUploadCoordinator coordinator, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Write, cancellationToken);
        if (denial is not null) return denial;
        if (contentId == Guid.Empty || DecodeHeader(request.Header) is not { } header) return Results.BadRequest();
        if (IdempotencyGate.ReadKey(context) is not { } key) return MissingIdempotencyKey();

        if (context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
            || !CloudAccessAuthorization.TryGetQuota(context, out var quotaBytes)) return CloudAccessAuthorization.QuotaExceeded(context);

        var descriptor = $"POST {vaultId:D}/documents/{contentId:D}/commit\n{request.Header}";
        return await IdempotencyGate.ExecuteAsync(idempotency, vaultId, key, descriptor, async ct =>
        {
            await using var uploadLock = await coordinator.AcquireAsync(vaultId, contentId, ct);
            var row = await contents.GetAsync(vaultId, contentId, ct);
            if (row is null) return new IdempotentOutcome(StatusCodes.Status404NotFound);
            if (row.State == DocumentContentState.Committed)
            {
                var existingBytes = await blocks.VerifyCompleteAsync(vaultId, contentId, row.TotalChunks, row.TotalContentBytes, ct);
                return row.Header is { } oldHeader && row.CiphertextBytes == existingBytes && oldHeader.AsSpan().SequenceEqual(header)
                    ? new IdempotentOutcome(StatusCodes.Status200OK)
                    : new IdempotentOutcome(StatusCodes.Status409Conflict);
            }
            if (row.State != DocumentContentState.Uploading) return new IdempotentOutcome(StatusCodes.Status409Conflict);

            long ciphertextBytes;
            try
            {
                ciphertextBytes = await blocks.VerifyCompleteAsync(vaultId, contentId, row.TotalChunks, row.TotalContentBytes, ct);
            }
            catch (DocumentContentInvalidException)
            {
                return new IdempotentOutcome(StatusCodes.Status409Conflict);
            }
            catch (DocumentContentNotFoundException)
            {
                return new IdempotentOutcome(StatusCodes.Status409Conflict);
            }

            if (ciphertextBytes != DocumentContentLimits.ExpectedCiphertextBytes(row.TotalContentBytes, row.TotalChunks))
                return new IdempotentOutcome(StatusCodes.Status409Conflict);

            if (!await quota.RenewAsync(accountId, vaultId, contentId, quotaBytes,
                    CloudQuotaReservationPolicy.UploadLifetime, ct)) return new IdempotentOutcome(StatusCodes.Status413PayloadTooLarge);

            // A lease tem de continuar detida no passo irreversível: se expirou, outra instância pode estar no upload.
            await uploadLock.EnsureHeldAsync(ct);
            var outcome = await contents.CommitAsync(vaultId, contentId, header, ciphertextBytes, ct);
            if (outcome != DocumentContentCommitOutcome.Conflict)
                await quota.ReleaseAsync(accountId, vaultId, contentId, CancellationToken.None);
            return outcome == DocumentContentCommitOutcome.Conflict
                ? new IdempotentOutcome(StatusCodes.Status409Conflict)
                : new IdempotentOutcome(StatusCodes.Status200OK);
        }, cancellationToken);
    }

    private static async Task<IResult> GetChunkAsync(Guid vaultId, Guid contentId, int index, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IDocumentContentsStore contents, IVaultDocumentContentStore blocks, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Read, cancellationToken);
        if (denial is not null) return denial;
        if (contentId == Guid.Empty || index < 0) return Results.BadRequest();

        // Only a committed content's blocks are ever served: one still uploading might change under the reader,
        // and one aborted is not there to read at all.
        var row = await contents.GetAsync(vaultId, contentId, cancellationToken);
        if (row is not { State: DocumentContentState.Committed } || index >= row.TotalChunks) return Results.NotFound();

        try
        {
            var stream = await blocks.OpenChunkAsync(vaultId, contentId, index, cancellationToken);
            return Results.Stream(stream, "application/octet-stream");
        }
        catch (DocumentContentNotFoundException)
        {
            return Results.NotFound();
        }
    }

    /// <summary>Gives up on an upload that has not been committed yet. A committed content is never removed here:
    /// deleting it is the metadata record's own tombstone, which keeps its blocks for a retention period this
    /// slice does not implement yet (ADR-0036 decision 4).</summary>
    private static async Task<IResult> AbortAsync(Guid vaultId, Guid contentId, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IDocumentContentsStore contents, IVaultDocumentContentStore blocks,
        IIdempotencyStore idempotency, ICloudQuotaReservationStore quota, IDocumentUploadCoordinator coordinator, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Write, cancellationToken);
        if (denial is not null) return denial;
        if (contentId == Guid.Empty) return Results.BadRequest();
        if (IdempotencyGate.ReadKey(context) is not { } key) return MissingIdempotencyKey();

        var descriptor = $"DELETE {vaultId:D}/documents/{contentId:D}";
        return await IdempotencyGate.ExecuteAsync(idempotency, vaultId, key, descriptor, async ct =>
        {
            await using var uploadLock = await coordinator.AcquireAsync(vaultId, contentId, ct);
            await uploadLock.EnsureHeldAsync(ct);
            var deleted = await blocks.DeleteIfAsync(vaultId, contentId, async token =>
            {
                var outcome = await contents.AbortAsync(vaultId, contentId, token);
                return outcome != DocumentContentAbortOutcome.Conflict;
            }, ct);
            if (!deleted) return new IdempotentOutcome(StatusCodes.Status409Conflict);
            if (context.Items[WebAuthKeys.AuthenticatedAccountId] is Guid accountId)
                await quota.ReleaseAsync(accountId, vaultId, contentId, CancellationToken.None);
            return IdempotentOutcome.NoContent;
        }, cancellationToken);
    }

    private static IResult MissingIdempotencyKey() => Results.BadRequest(new { error = "missing-idempotency-key" });

    private static byte[]? DecodeHeader(string? value)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length % 4 == 1 || value.Any(character =>
                    !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
                return null;
            var decoded = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4));
            return decoded.Length is > 0 and <= DocumentContentLimits.MaximumHeaderBytes && ToBase64Url(decoded) == value ? decoded : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string ToBase64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal sealed record BeginRequest(int TotalChunks, long TotalContentBytes);
    internal sealed record CommitRequest(string Header);
    private sealed record MetadataResponse(string State, int TotalChunks, long TotalContentBytes, string? Header);
}
