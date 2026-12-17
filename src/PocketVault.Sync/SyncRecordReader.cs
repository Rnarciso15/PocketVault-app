// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>
/// Obtém um envelope cifrado ativo pelo caminho autorizado. Não desencripta nem persiste o resultado.
/// </summary>
public sealed class SyncRecordReader(HttpClient client)
{
    public async Task<SyncRecord> ReadAsync(Guid vaultId, SyncRecordType recordType, Guid recordId,
        CancellationToken cancellationToken = default)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        if (recordId == Guid.Empty) throw new ArgumentException("A record identifier is required.", nameof(recordId));
        var route = Route(recordType);

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"api/vaults/{vaultId:D}/records/{route}/{recordId:D}");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new SyncTransportException("The sync session is not authorised for this vault.");
        if (!response.IsSuccessStatusCode)
            throw new SyncTransportException("The sync service did not answer.");

        var maximum = SyncEnvelopeLimits.For(recordType);
        // Base64Url needs at most four characters for every three bytes. The JSON framing is small
        // and bounded separately here, before JsonDocument can reserve memory from an advertised size.
        var maximumJsonBytes = ((maximum + 2L) / 3L * 4L) + 1024L;
        if (response.Content.Headers.ContentLength is > 0 and var length && length > maximumJsonBytes)
            throw Malformed();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[checked((int)maximumJsonBytes + 1)];
        try
        {
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await body.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
            }
            if (total == buffer.Length) throw Malformed();

            using var document = JsonDocument.Parse(buffer.AsMemory(0, total));
            return ReadRecord(document.RootElement, recordId, maximum);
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

    private static SyncRecord ReadRecord(JsonElement root, Guid expectedId, int maximumEnvelopeBytes)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Malformed();
        if (Text(Property(root, "recordId")) is not { } rawId
            || !Guid.TryParseExact(rawId, "D", out var recordId)
            || recordId != expectedId)
            throw Malformed();
        if (!VaultRecordRevision.TryParse(Text(Property(root, "revision")), out var revision))
            throw Malformed();
        if (Text(Property(root, "envelope")) is not { } encoded
            || DecodeEnvelope(encoded, maximumEnvelopeBytes) is not { } envelope)
            throw Malformed();

        return new SyncRecord(recordId, revision, envelope);
    }

    private static byte[]? DecodeEnvelope(string value, int maximumBytes)
    {
        if (value.Length == 0 || value.Length > ((maximumBytes + 2L) / 3L * 4L) || value.Length % 4 == 1
            || value.Any(character => !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z'
                or >= '0' and <= '9' or '-' or '_')))
            return null;

        try
        {
            var decoded = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/')
                + new string('=', (4 - value.Length % 4) % 4));
            return decoded.Length is > 0 && decoded.Length <= maximumBytes && Encode(decoded) == value
                ? decoded
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string Route(SyncRecordType type) => type switch
    {
        SyncRecordType.Entry => "entries",
        SyncRecordType.Note => "notes",
        SyncRecordType.Document => "documents",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static JsonElement? Property(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value : null;

    private static string? Text(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static string Encode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static SyncTransportException Malformed() =>
        new("The sync service answered with something else.");
}
