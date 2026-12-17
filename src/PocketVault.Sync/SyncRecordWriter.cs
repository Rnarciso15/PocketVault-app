// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>
/// Envia envelopes já cifrados com CAS e uma chave de idempotência que pertence à outbox.
/// Não gera revisões, não repete pedidos e não conhece plaintext nem material de unlock.
/// </summary>
public sealed class SyncRecordWriter(HttpClient client)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<SyncWriteOutcome> CreateAsync(Guid vaultId, SyncRecordType recordType, SyncRecord record,
        Guid idempotencyKey, CancellationToken cancellationToken = default, Guid? documentContentId = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        Validate(vaultId, recordType, record.RecordId, record.Revision, record.Envelope, idempotencyKey);
        ValidateDocumentContentId(recordType, documentContentId);
        return SendWithAcknowledgementAsync(HttpMethod.Post,
            $"api/vaults/{vaultId:D}/records/{Route(recordType)}",
            new CreateRequest(record.RecordId, Revision(record.Revision), Encode(record.Envelope), documentContentId),
            record.RecordId, record.Revision, idempotencyKey, HttpStatusCode.Created, cancellationToken);
    }

    public Task<SyncWriteOutcome> UpdateAsync(Guid vaultId, SyncRecordType recordType, Guid recordId,
        long expectedRevision, long revision, byte[] envelope, Guid idempotencyKey,
        CancellationToken cancellationToken = default, Guid? documentContentId = null)
    {
        Validate(vaultId, recordType, recordId, revision, envelope, idempotencyKey);
        ValidateDocumentContentId(recordType, documentContentId);
        if (!VaultRecordRevision.IsValid(expectedRevision))
            throw new ArgumentOutOfRangeException(nameof(expectedRevision));
        if (expectedRevision == revision)
            throw new ArgumentException("A new revision is required.", nameof(revision));
        return SendWithAcknowledgementAsync(HttpMethod.Put,
            $"api/vaults/{vaultId:D}/records/{Route(recordType)}/{recordId:D}",
            new UpdateRequest(Revision(expectedRevision), Revision(revision), Encode(envelope), documentContentId),
            recordId, revision, idempotencyKey, HttpStatusCode.OK, cancellationToken);
    }

    public async Task<SyncWriteOutcome> DeleteAsync(Guid vaultId, SyncRecordType recordType, Guid recordId,
        long expectedRevision, long tombstoneRevision, Guid idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentifiers(vaultId, recordType, recordId, idempotencyKey);
        if (!VaultRecordRevision.IsValid(expectedRevision))
            throw new ArgumentOutOfRangeException(nameof(expectedRevision));
        if (!VaultRecordRevision.IsValid(tombstoneRevision))
            throw new ArgumentOutOfRangeException(nameof(tombstoneRevision));
        if (expectedRevision == tombstoneRevision)
            throw new ArgumentException("A new revision is required.", nameof(tombstoneRevision));

        using var response = await SendAsync(HttpMethod.Delete,
            $"api/vaults/{vaultId:D}/records/{Route(recordType)}/{recordId:D}",
            new DeleteRequest(Revision(expectedRevision), Revision(tombstoneRevision)), idempotencyKey,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict) return SyncWriteOutcome.Conflict;
        RequireAuthorised(response);
        if (response.StatusCode != HttpStatusCode.NoContent) throw Unavailable();
        return SyncWriteOutcome.Applied;
    }

    private async Task<SyncWriteOutcome> SendWithAcknowledgementAsync(HttpMethod method, string path, object body,
        Guid expectedId, long expectedRevision, Guid idempotencyKey, HttpStatusCode success,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, path, body, idempotencyKey, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict) return SyncWriteOutcome.Conflict;
        RequireAuthorised(response);
        if (response.StatusCode != success) throw Unavailable();
        await ReadAcknowledgementAsync(response, expectedId, expectedRevision, cancellationToken).ConfigureAwait(false);
        return SyncWriteOutcome.Applied;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object body,
        Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body, Json);
        try
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("Idempotency-Key", idempotencyKey.ToString("D"));
            // ADR-0063 (modo observação): declara que este binário preserva membros desconhecidos. É uma
            // declaração, não uma prova; o servidor não recusa nada por causa dela nesta fase.
            request.Headers.Add(ClientCapability.HeaderName, ClientCapability.CurrentHeaderValue);
            request.Content = new ByteArrayContent(bytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
            {
                CharSet = "utf-8"
            };
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static async Task ReadAcknowledgementAsync(HttpResponseMessage response, Guid expectedId,
        long expectedRevision, CancellationToken cancellationToken)
    {
        const int maximumBytes = 1024;
        if (response.Content.Headers.ContentLength is > maximumBytes) throw Malformed();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[maximumBytes + 1];
        try
        {
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
            }
            if (total == buffer.Length) throw Malformed();

            using var document = JsonDocument.Parse(buffer.AsMemory(0, total));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || Text(root, "recordId") is not { } rawId
                || !Guid.TryParseExact(rawId, "D", out var recordId)
                || recordId != expectedId
                || !VaultRecordRevision.TryParse(Text(root, "revision"), out var revision)
                || revision != expectedRevision)
                throw Malformed();
        }
        catch (JsonException)
        {
            throw Malformed();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static void Validate(Guid vaultId, SyncRecordType recordType, Guid recordId, long revision,
        byte[] envelope, Guid idempotencyKey)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ValidateIdentifiers(vaultId, recordType, recordId, idempotencyKey);
        if (!VaultRecordRevision.IsValid(revision)) throw new ArgumentOutOfRangeException(nameof(revision));
        if (envelope.Length == 0 || envelope.Length > SyncEnvelopeLimits.For(recordType))
            throw new ArgumentOutOfRangeException(nameof(envelope));
    }

    private static void ValidateIdentifiers(Guid vaultId, SyncRecordType recordType, Guid recordId,
        Guid idempotencyKey)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        if (recordId == Guid.Empty) throw new ArgumentException("A record identifier is required.", nameof(recordId));
        if (idempotencyKey == Guid.Empty)
            throw new ArgumentException("An idempotency key is required.", nameof(idempotencyKey));
        _ = Route(recordType);
    }

    private static void ValidateDocumentContentId(SyncRecordType recordType, Guid? documentContentId)
    {
        if ((recordType == SyncRecordType.Document
                && (!documentContentId.HasValue || documentContentId.Value == Guid.Empty))
            || (recordType != SyncRecordType.Document && documentContentId.HasValue))
            throw new ArgumentException("A valid document content identifier is required.", nameof(documentContentId));
    }

    private static void RequireAuthorised(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new SyncTransportException("The sync session is not authorised for this vault.");
    }

    private static string Route(SyncRecordType type) => type switch
    {
        SyncRecordType.Entry => "entries",
        SyncRecordType.Note => "notes",
        SyncRecordType.Document => "documents",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static string Revision(long value) => VaultRecordRevision.ToCanonicalString(value);

    private static string Encode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static SyncTransportException Malformed() =>
        new("The sync service answered with something else.");

    private static SyncTransportException Unavailable() =>
        new("The sync service did not answer.");

    private sealed record CreateRequest(Guid RecordId, string Revision, string Envelope, Guid? ContentId);
    private sealed record UpdateRequest(string ExpectedRevision, string Revision, string Envelope, Guid? ContentId);
    private sealed record DeleteRequest(string ExpectedRevision, string Revision);
}
