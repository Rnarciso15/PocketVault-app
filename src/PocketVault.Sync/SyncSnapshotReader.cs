// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Net;
using System.Text.Json;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>Lê a vista estável usada apenas para recuperar de um cursor que já não é utilizável.</summary>
/// <remarks>
/// Não aplica nada localmente. A aplicação acumula páginas válidas e decide quando as pode trocar numa só
/// transação; assim, uma página expirada ou malformada não altera o cofre.
/// </remarks>
public sealed class SyncSnapshotReader(HttpClient client) : ISyncSnapshotSource
{
    private const int MaximumPage = SyncResponseLimits.PageSize;

    public async Task<SyncSnapshot> CreateAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        RequireVault(vaultId);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/vaults/{vaultId:D}/sync-snapshots");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new SyncTransportException("The sync session is not authorised for this vault.");
        if (!response.IsSuccessStatusCode) throw new SyncTransportException("The sync service did not answer.");
        using var document = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        return ReadSnapshot(document.RootElement);
    }

    public async Task<SyncSnapshotPage> ReadPageAsync(Guid vaultId, SyncSnapshot snapshot, int offset,
        CancellationToken cancellationToken = default)
    {
        RequireVault(vaultId);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.SnapshotId == Guid.Empty || snapshot.StoreVersion < 0 || offset < 0)
            throw new ArgumentOutOfRangeException(nameof(snapshot));

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"api/vaults/{vaultId:D}/sync-snapshots/{snapshot.SnapshotId:D}?offset={offset.ToString(CultureInfo.InvariantCulture)}");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new SyncSnapshotExpiredException();
        if (!response.IsSuccessStatusCode) throw new SyncTransportException("The sync service did not answer.");
        using var document = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        return ReadPage(document.RootElement, snapshot);
    }

    private static SyncSnapshot ReadSnapshot(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !Guid.TryParseExact(Text(Property(root, "snapshotId")), "D", out var snapshotId)
            || snapshotId == Guid.Empty
            || !TryPosition(Property(root, "storeVersion"), out var version)
            || Text(Property(root, "expiresUtc")) is not { } expirationText
            || !DateTimeOffset.TryParse(expirationText, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var expiresUtc))
            throw Malformed();
        return new SyncSnapshot(snapshotId, version, expiresUtc);
    }

    private static SyncSnapshotPage ReadPage(JsonElement root, SyncSnapshot expected)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !Guid.TryParseExact(Text(Property(root, "snapshotId")), "D", out var snapshotId)
            || snapshotId != expected.SnapshotId
            || !TryPosition(Property(root, "storeVersion"), out var version) || version != expected.StoreVersion
            || Property(root, "hasMore") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } more
            || Property(root, "records") is not { ValueKind: JsonValueKind.Array } records
            || records.GetArrayLength() > MaximumPage)
            throw Malformed();

        var mutations = new List<SyncRemoteMutation>(records.GetArrayLength());
        var identities = new HashSet<(VaultRecordType, Guid)>();
        foreach (var record in records.EnumerateArray())
        {
            if (record.ValueKind != JsonValueKind.Object
                || !TryRecordType(Text(Property(record, "recordType")), out var type)
                || !Guid.TryParseExact(Text(Property(record, "recordId")), "D", out var id) || id == Guid.Empty
                || !VaultRecordRevision.TryParse(Text(Property(record, "revision")), out var revision)
                || Text(Property(record, "envelope")) is not { } envelopeText
                || !TryDecodeEnvelope(envelopeText, type, out var envelope)
                || !identities.Add((type, id)))
                throw Malformed();
            mutations.Add(new SyncRemoteMutation(type, id, revision, envelope, false));
        }
        if (more.GetBoolean() && mutations.Count == 0) throw Malformed();
        return new SyncSnapshotPage(version, snapshotId, mutations, more.GetBoolean());
    }

    private static async Task<BoundedSyncJsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken token)
    {
        return await SyncResponseBodyReader.ReadJsonAsync(response, SyncResponseLimits.PageJsonBytes, token)
            .ConfigureAwait(false);
    }

    private static bool TryRecordType(string? text, out VaultRecordType type)
    {
        type = text switch { "entries" => VaultRecordType.Entry, "notes" => VaultRecordType.Note, "documents" => VaultRecordType.Document, _ => 0 };
        return type != 0;
    }

    private static bool TryDecodeEnvelope(string text, VaultRecordType type, out byte[] envelope)
    {
        envelope = [];
        var maximum = type switch { VaultRecordType.Entry => SyncEnvelopeLimits.EntryBytes, VaultRecordType.Note => SyncEnvelopeLimits.NoteBytes, VaultRecordType.Document => SyncEnvelopeLimits.DocumentBytes, _ => 0 };
        if (text.Length == 0 || text.Length > ((maximum + 2L) / 3L * 4L) || text.Length % 4 == 1
            || text.Any(character => !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            return false;
        try
        {
            envelope = Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/') + new string('=', (4 - text.Length % 4) % 4));
            return envelope.Length is > 0 && envelope.Length <= maximum
                && Convert.ToBase64String(envelope).TrimEnd('=').Replace('+', '-').Replace('/', '_') == text;
        }
        catch (FormatException) { return false; }
    }

    private static JsonElement? Property(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value : null;
    private static string? Text(JsonElement? element) => element is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static bool TryPosition(JsonElement? element, out long position)
    {
        position = -1;
        var text = Text(element);
        return text is { Length: > 0 and <= 19 } && (text.Length == 1 || text[0] != '0')
            && text.All(character => character is >= '0' and <= '9')
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out position) && position >= 0;
    }
    private static void RequireVault(Guid vaultId) { if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId)); }
    private static SyncTransportException Malformed() => new("The sync service answered with something else.");
}

/// <summary>O token da vista desapareceu antes de a recuperação poder ser validada.</summary>
public sealed class SyncSnapshotExpiredException : Exception
{
    public SyncSnapshotExpiredException() : base("The sync snapshot is no longer available.") { }
}
