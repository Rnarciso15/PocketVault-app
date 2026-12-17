// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using PocketVault.Core.Vaults;

using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Auth;

internal static class EncryptedVaultRecordEndpoints
{
    public static void MapEncryptedVaultRecords(this WebApplication app)
    {
        // The public route vocabulary is intentionally closed. The store enum never leaks as
        // an extensible transport contract and an unknown type cannot reach persistence.
        // The change log is per vault, not per record type: a client reconciling its position
        // needs one ordered history, not two that interleave invisibly.
        app.MapGet("/api/vaults/{vaultId:guid}/changes", ReadChangesAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        app.MapPost("/api/vaults/{vaultId:guid}/sync-snapshots", CreateSnapshotAsync)
            .RequireWebAntiforgeryOrDesktopBearer().RequireRateLimiting(WritesRateLimiterPolicy);
        app.MapGet("/api/vaults/{vaultId:guid}/sync-snapshots/{snapshotId:guid}", ReadSnapshotAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);

        var group = app.MapGroup("/api/vaults/{vaultId:guid}/records/{recordType:regex(^(entries|notes|documents)$)}");
        group.AddEndpointFilter<QuotaLockUnavailableFilter>();

        group.MapGet("", ListAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        group.MapGet("/{recordId:guid}", GetAsync).RequireRateLimiting(AccountRateLimitPolicies.VaultReadsPolicy);
        // ObserveClientCapability (ADR-0063, modo observação) vem depois da autorização/antiforgery: só conta escritas
        // autorizadas e nunca altera o resultado.
        group.MapPost("", CreateAsync).WithMetadata(new ExtensionEntryWriteEndpoint()).RequireCors("extension").RequireWebAntiforgeryOrDesktopBearer().ObserveClientCapability().RequireRateLimiting(WritesRateLimiterPolicy);
        group.MapPut("/{recordId:guid}", UpdateAsync).WithMetadata(new ExtensionEntryWriteEndpoint()).RequireCors("extension").RequireWebAntiforgeryOrDesktopBearer().ObserveClientCapability().RequireRateLimiting(WritesRateLimiterPolicy);
        group.MapDelete("/{recordId:guid}", DeleteAsync).RequireWebAntiforgeryOrDesktopBearer().ObserveClientCapability().RequireRateLimiting(WritesRateLimiterPolicy);
    }

    /// <summary>Nome da política de escrita registada por <c>AddAccountRateLimits</c>.</summary>
    public const string WritesRateLimiterPolicy = "writes";

    private static async Task<IResult> ListAsync(Guid vaultId, string recordType, string? after, string? limit, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Read, cancellationToken);
        if (denial is not null) return denial;

        Guid? afterRecordId = null;
        if (after is not null)
        {
            if (!Guid.TryParseExact(after, "D", out var parsedAfter) || parsedAfter == Guid.Empty
                || !string.Equals(after, parsedAfter.ToString("D"), StringComparison.Ordinal))
                return Results.BadRequest();
            afterRecordId = parsedAfter;
        }

        var pageLimit = 100;
        if (limit is not null && (!int.TryParse(limit, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out pageLimit) || pageLimit is < 1 or > 100))
            return Results.BadRequest();

        var type = ToRecordType(recordType);
        if (afterRecordId is Guid cursor && !await store.CursorExistsAsync(vaultId, type, cursor, cancellationToken))
            return Results.BadRequest();

        var page = await store.ListPageAsync(vaultId, type, afterRecordId, pageLimit, cancellationToken);
        return Results.Json(new RecordPageResponse(page.Records.Select(ToResponse).ToArray(), page.NextAfter));
    }

    private static async Task<IResult> GetAsync(Guid vaultId, string recordType, Guid recordId, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Read, cancellationToken);
        if (denial is not null) return denial;
        if (recordId == Guid.Empty) return Results.BadRequest();

        var record = await store.GetAsync(vaultId, ToRecordType(recordType), recordId, cancellationToken);
        return record is null ? Results.NotFound() : Results.Json(ToResponse(record));
    }

    private static async Task<IResult> CreateAsync(Guid vaultId, string recordType, CreateRequest request, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, IIdempotencyStore idempotency,
        IDocumentContentsStore documentContents, IVaultDocumentContentStore documentBlocks, ICloudQuotaReservationStore quota, ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Write, cancellationToken);
        if (denial is not null) return denial;
        var type = ToRecordType(recordType);
        if (request.RecordId == Guid.Empty || (type == EncryptedVaultRecordType.VaultDocument
                ? request.ContentId is not { } contentId || contentId == Guid.Empty
                : request.ContentId is not null)
            || !VaultRecordRevision.TryParse(request.Revision, out var revision)
            || DecodeEnvelope(request.Envelope, ToRecordType(recordType)) is not { } envelope)
            return Results.BadRequest();
        // O token estreito da extensão só cria à revisão 1 e só avança uma revisão por escrita: um token roubado não
        // consegue fixar revisões arbitrárias (nem esgotar o intervalo) nas entradas do utilizador.
        if (context.Items[WebAuthKeys.ValidatedExtensionEntryWriter] is true && revision != 1) return Results.BadRequest();
        if (IdempotencyGate.ReadKey(context) is not { } key) return MissingIdempotencyKey();

        var descriptor = $"POST {vaultId:D}/{recordType}\n{request.RecordId:D}\n{request.Revision}\n{request.Envelope}\n{request.ContentId}";
        if (context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
            || !CloudAccessAuthorization.TryGetQuota(context, out var quotaBytes)) return CloudAccessAuthorization.QuotaExceeded(context);
        return await IdempotencyGate.ExecuteAsync(idempotency, vaultId, key, descriptor, async ct =>
        {
            var result = type == EncryptedVaultRecordType.VaultDocument
                ? await store.CreateDocumentAsync(accountId, vaultId, request.RecordId, revision, envelope, quotaBytes, request.ContentId!.Value, ct)
                : await store.CreateAsync(accountId, vaultId, type, request.RecordId, revision, envelope, quotaBytes, ct);
            if (type == EncryptedVaultRecordType.VaultDocument && result != EncryptedVaultRecordMutationResult.Applied)
                await CleanupAbortedContentAsync(vaultId, request.ContentId!.Value, documentContents, documentBlocks, quota, loggerFactory.CreateLogger("PocketVault.DocumentLifecycle"));
            return result switch
            {
                EncryptedVaultRecordMutationResult.Applied => new IdempotentOutcome(StatusCodes.Status201Created, Mutation(request.RecordId, revision)),
                EncryptedVaultRecordMutationResult.QuotaExceeded => new IdempotentOutcome(StatusCodes.Status413PayloadTooLarge),
                _ => new IdempotentOutcome(StatusCodes.Status409Conflict)
            };
        },
            cancellationToken);
    }

    private static async Task<IResult> UpdateAsync(Guid vaultId, string recordType, Guid recordId, UpdateRequest request, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, IIdempotencyStore idempotency,
        IDocumentContentsStore documentContents, IVaultDocumentContentStore documentBlocks, ICloudQuotaReservationStore quota, ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Write, cancellationToken);
        if (denial is not null) return denial;
        var type = ToRecordType(recordType);
        if (recordId == Guid.Empty || (type == EncryptedVaultRecordType.VaultDocument
                ? request.ContentId is { } newContentId && (newContentId == Guid.Empty
                    || request.PreviousContentId is { } previousContentId && (previousContentId == Guid.Empty || newContentId == previousContentId))
                    || request.ContentId is null && request.PreviousContentId is not null
                : request.ContentId is not null || request.PreviousContentId is not null)
            || !VaultRecordRevision.TryParse(request.ExpectedRevision, out var expected)
            || !VaultRecordRevision.TryParse(request.Revision, out var revision)
            || DecodeEnvelope(request.Envelope, ToRecordType(recordType)) is not { } envelope)
            return Results.BadRequest();
        if (context.Items[WebAuthKeys.ValidatedExtensionEntryWriter] is true && revision != expected + 1) return Results.BadRequest();
        if (IdempotencyGate.ReadKey(context) is not { } key) return MissingIdempotencyKey();

        var descriptor = $"PUT {vaultId:D}/{recordType}/{recordId:D}\n{request.ExpectedRevision}\n{request.Revision}\n{request.Envelope}\n{request.PreviousContentId}\n{request.ContentId}";
        if (context.Items[WebAuthKeys.AuthenticatedAccountId] is not Guid accountId
            || !CloudAccessAuthorization.TryGetQuota(context, out var quotaBytes)) return CloudAccessAuthorization.QuotaExceeded(context);
        return await IdempotencyGate.ExecuteAsync(idempotency, vaultId, key, descriptor, async ct =>
        {
            var result = type == EncryptedVaultRecordType.VaultDocument && request.ContentId is { } contentId
                ? await store.UpdateDocumentAsync(accountId, vaultId, recordId, expected, revision, envelope, quotaBytes,
                    request.PreviousContentId, contentId, ct)
                : await store.UpdateAsync(accountId, vaultId, type, recordId, expected, revision, envelope, quotaBytes, ct);
            if (type == EncryptedVaultRecordType.VaultDocument)
            {
                if (request.PreviousContentId is { } previousContentId && result == EncryptedVaultRecordMutationResult.Applied)
                    await CleanupAbortedContentAsync(vaultId, previousContentId, documentContents, documentBlocks, quota, loggerFactory.CreateLogger("PocketVault.DocumentLifecycle"));
                else if (request.ContentId is { } unlinkedContentId && result != EncryptedVaultRecordMutationResult.Applied)
                    await CleanupAbortedContentAsync(vaultId, unlinkedContentId, documentContents, documentBlocks, quota, loggerFactory.CreateLogger("PocketVault.DocumentLifecycle"));
            }
            return result switch
            {
                EncryptedVaultRecordMutationResult.Applied => new IdempotentOutcome(StatusCodes.Status200OK, Mutation(recordId, revision)),
                EncryptedVaultRecordMutationResult.QuotaExceeded => new IdempotentOutcome(StatusCodes.Status413PayloadTooLarge),
                _ => new IdempotentOutcome(StatusCodes.Status409Conflict)
            };
        },
            cancellationToken);
    }

    private static async Task<IResult> DeleteAsync(Guid vaultId, string recordType, Guid recordId, [FromBody] DeleteRequest request,
        HttpContext context, VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, IIdempotencyStore idempotency,
        IDocumentContentsStore documentContents, IVaultDocumentContentStore documentBlocks, ICloudQuotaReservationStore quota, ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Write, cancellationToken);
        if (denial is not null) return denial;
        var type = ToRecordType(recordType);
        if (recordId == Guid.Empty || (type == EncryptedVaultRecordType.VaultDocument
                ? request.ContentId is { } contentId && contentId == Guid.Empty
                : request.ContentId is not null)
            || !VaultRecordRevision.TryParse(request.ExpectedRevision, out var expected)
            || !VaultRecordRevision.TryParse(request.Revision, out var tombstoneRevision))
            return Results.BadRequest();
        if (IdempotencyGate.ReadKey(context) is not { } key) return MissingIdempotencyKey();

        var descriptor = $"DELETE {vaultId:D}/{recordType}/{recordId:D}\n{request.ExpectedRevision}\n{request.Revision}\n{request.ContentId}";
        return await IdempotencyGate.ExecuteAsync(idempotency, vaultId, key, descriptor, async ct =>
        {
            var deleted = type == EncryptedVaultRecordType.VaultDocument
                ? await store.DeleteDocumentAsync(vaultId, recordId, expected, tombstoneRevision, request.ContentId, ct)
                : await store.DeleteAsync(vaultId, type, recordId, expected, tombstoneRevision, ct);
            if (deleted && type == EncryptedVaultRecordType.VaultDocument && request.ContentId is { } contentId)
                await CleanupAbortedContentAsync(vaultId, contentId, documentContents, documentBlocks, quota, loggerFactory.CreateLogger("PocketVault.DocumentLifecycle"));
            return deleted ? IdempotentOutcome.NoContent : new IdempotentOutcome(StatusCodes.Status409Conflict);
        },
            cancellationToken);
    }

    private static async Task CleanupAbortedContentAsync(Guid vaultId, Guid contentId,
        IDocumentContentsStore metadata, IVaultDocumentContentStore blocks, ICloudQuotaReservationStore quota,
        ILogger logger)
    {
        try
        {
            var current = await metadata.GetAsync(vaultId, contentId, CancellationToken.None).ConfigureAwait(false);
            if (current is { State: DocumentContentState.Aborted })
                await blocks.DeleteIfAsync(vaultId, contentId, async ct =>
                    (await metadata.GetAsync(vaultId, contentId, ct).ConfigureAwait(false)) is { State: DocumentContentState.Aborted },
                    CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A row aborted in SQL stays unavailable and is retried by the startup/hourly cleanup service.
            logger.LogWarning("Não foi possível limpar blocos de documento; a limpeza será repetida.");
        }
        try
        {
            await quota.ReleaseUploadAsync(vaultId, contentId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            logger.LogWarning("Não foi possível libertar a reserva de upload; a limpeza será repetida.");
        }
    }

    private static IResult MissingIdempotencyKey() => Results.BadRequest(new { error = "missing-idempotency-key" });

    /// <summary>
    /// As alterações a seguir a <c>since</c>, em ordem, com a posição atual do cofre. O cliente
    /// terminou de reconciliar quando <c>storeVersion</c> é igual ao <c>storeVersion</c> da última
    /// alteração devolvida, ou quando não vêm alterações nenhumas.
    /// </summary>
    private static async Task<IResult> ReadChangesAsync(Guid vaultId, long? since, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Sync, cancellationToken);
        if (denial is not null) return denial;
        if (since is < 0) return Results.BadRequest();

        long storeVersion;
        IReadOnlyList<VaultChange> changes;
        try { (storeVersion, changes) = await store.ReadChangesAsync(vaultId, since ?? 0, MaximumChangePage, cancellationToken); }
        catch (VaultChangeHistoryExpiredException)
        {
            // O histórico foi compactado para lá deste cursor: o cliente ressincroniza pelo snapshot.
            return Results.Json(new { error = "resync-required" }, statusCode: StatusCodes.Status410Gone);
        }
        return Results.Json(new ChangePageResponse(
            Number(storeVersion),
            changes.Select(change => new ChangeResponse(
                Number(change.StoreVersion),
                RecordTypeName(change.RecordType),
                change.RecordId,
                VaultRecordRevision.ToCanonicalString(change.Revision),
                change.IsDeleted,
                change.Envelope is null ? null : ToBase64Url(change.Envelope))).ToArray()));
    }

    private static async Task<IResult> CreateSnapshotAsync(Guid vaultId, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, CancellationToken cancellationToken)
    {
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Sync, cancellationToken);
        if (denial is not null) return denial;
        var snapshot = await store.CreateSnapshotAsync(vaultId, DateTimeOffset.UtcNow.AddMinutes(5), cancellationToken);
        return Results.Json(new SnapshotResponse(snapshot.SnapshotId, Number(snapshot.StoreVersion), snapshot.ExpiresUtc));
    }

    private static async Task<IResult> ReadSnapshotAsync(Guid vaultId, Guid snapshotId, int? offset, HttpContext context,
        VaultAuthorizationService authorization, CloudEntitlementService entitlements, IEncryptedVaultRecordStore store, CancellationToken cancellationToken)
    {
        if (offset is < 0) return Results.BadRequest();
        var denial = await CloudAccessAuthorization.RequireVaultAsync(context, vaultId, authorization, entitlements, CloudRequestOperation.Sync, cancellationToken);
        if (denial is not null) return denial;
        var page = await store.ReadSnapshotAsync(snapshotId, vaultId, offset ?? 0, MaximumSnapshotPage, cancellationToken);
        if (page is null) return Results.NotFound();
        return Results.Json(new SnapshotPageResponse(Number(page.Snapshot.StoreVersion), page.Snapshot.SnapshotId,
            page.Records.Select(ToSnapshotResponse).ToArray(), page.HasMore));
    }

    private static string RecordTypeName(EncryptedVaultRecordType type) => type switch
    {
        EncryptedVaultRecordType.VaultEntry => "entries",
        EncryptedVaultRecordType.VaultNote => "notes",
        EncryptedVaultRecordType.VaultDocument => "documents",
        _ => throw new InvalidOperationException("Unknown record type in the change log.")
    };

    // The route regex above is this method's only guard: an unmatched string never reaches here. "documents" is
    // metadata only (name, kind, hashes, up to 256 linked entry ids, ADR-0036 decision 4) — the block content
    // that metadata points at lives in document_contents and on disk, reached through VaultDocumentContentEndpoints,
    // never through this CRUD group.
    private static EncryptedVaultRecordType ToRecordType(string recordType) => recordType switch
    {
        "entries" => EncryptedVaultRecordType.VaultEntry,
        "documents" => EncryptedVaultRecordType.VaultDocument,
        _ => EncryptedVaultRecordType.VaultNote
    };

    private static byte[]? DecodeEnvelope(string? value, EncryptedVaultRecordType type)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length % 4 == 1 || value.Any(character =>
                    !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
                return null;
            var decoded = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4));
            // The limit is the type's own (ADR-0036): a note may not take the room of an entry.
            return decoded.Length is > 0 && decoded.Length <= EncryptedVaultRecordLimits.For(type) && ToBase64Url(decoded) == value
                ? decoded
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Only a live record is ever served. A null envelope means a tombstone reached a read that
    /// filters tombstones out, which is a broken invariant rather than a representable response,
    /// so it fails closed instead of being served as something.
    /// </summary>
    private static RecordResponse ToResponse(EncryptedVaultRecord record) =>
        record.Envelope is { } envelope
            ? new(record.RecordId, VaultRecordRevision.ToCanonicalString(record.Revision), ToBase64Url(envelope))
            : throw new InvalidOperationException("An encrypted record read returned a tombstone.");

    private static SnapshotRecordResponse ToSnapshotResponse(EncryptedVaultRecord record) =>
        record.Envelope is { } envelope
            ? new(RecordTypeName(record.RecordType), record.RecordId, VaultRecordRevision.ToCanonicalString(record.Revision), ToBase64Url(envelope))
            : throw new InvalidOperationException("An encrypted record read returned a tombstone.");

    /// <summary>The accepted revision is the one the client chose; the server never invents one.</summary>
    private static RecordMutationResponse Mutation(Guid recordId, long revision) =>
        new(recordId, VaultRecordRevision.ToCanonicalString(revision));

    private static string ToBase64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>A page a client must be able to hold in memory while it reconciles.</summary>
    private const int MaximumChangePage = 16;
    private const int MaximumSnapshotPage = 16;

    // StoreVersion travels as text for the same reason a revision does: one representation, and
    // no dependency on what a JSON number happens to hold exactly on the other side.
    private static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // Revisions cross as canonical decimal text, not JSON numbers: the range reaches 2^62 and a
    // JavaScript number is only exact to 2^53-1, so a revision written by the Desktop could not
    // survive the round trip through a browser client.
    internal sealed record CreateRequest(Guid RecordId, string Revision, string Envelope, Guid? ContentId);
    internal sealed record UpdateRequest(string ExpectedRevision, string Revision, string Envelope, Guid? PreviousContentId, Guid? ContentId);
    internal sealed record DeleteRequest(string ExpectedRevision, string Revision, Guid? ContentId);
    private sealed record RecordResponse(Guid RecordId, string Revision, string Envelope);
    private sealed record RecordPageResponse(IReadOnlyList<RecordResponse> Records, Guid? NextAfter);
    private sealed record RecordMutationResponse(Guid RecordId, string Revision);
    private sealed record ChangeResponse(string StoreVersion, string RecordType, Guid RecordId, string Revision, bool IsDeleted, string? Envelope);
    private sealed record ChangePageResponse(string StoreVersion, IReadOnlyList<ChangeResponse> Changes);
    private sealed record SnapshotResponse(Guid SnapshotId, string StoreVersion, DateTimeOffset ExpiresUtc);
    private sealed record SnapshotRecordResponse(string RecordType, Guid RecordId, string Revision, string Envelope);
    private sealed record SnapshotPageResponse(string StoreVersion, Guid SnapshotId, IReadOnlyList<SnapshotRecordResponse> Records, bool HasMore);
}
