// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Net;
using System.Text.Json;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>
/// Lê a história de um cofre na store cifrada. É a única coisa no Desktop que fala com a rede.
/// </summary>
/// <remarks>
/// <para>Não desencripta, não guarda nada e não toca no <c>vault.db</c>: devolve o que o servidor
/// diz ter mudado, e quem chama decide o que fazer. Não conhece a password principal, a MK nem a
/// VEK, e nenhuma delas é credencial de API (ADR-0027).</para>
/// <para>Fala fechado: uma resposta que não corresponda exatamente ao contrato é recusada. O
/// leitor valida ordem, contiguidade e coerência da página, mas não consegue provar a completude
/// contra um servidor comprometido que invente uma história internamente coerente (ADR-0031).</para>
/// </remarks>
public sealed class SyncChangeReader(HttpClient client)
{
    /// <summary>O servidor pagina a 16 para manter cada resposta dentro do orçamento agregado de bytes.</summary>
    public const int MaximumPage = SyncResponseLimits.PageSize;

    /// <summary>As alterações a seguir a <paramref name="since"/>, tal como o servidor as descreve.</summary>
    public async Task<SyncChangePage> ReadAsync(Guid vaultId, long since, CancellationToken cancellationToken = default)
    {
        if (vaultId == Guid.Empty) throw new ArgumentException("A vault identifier is required.", nameof(vaultId));
        if (since < 0) throw new ArgumentOutOfRangeException(nameof(since));

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"api/vaults/{vaultId:D}/changes?since={since.ToString(CultureInfo.InvariantCulture)}");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Gone) throw new SyncResynchronizationRequiredException();
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new SyncTransportException("The sync session is not authorised for this vault.");
        if (!response.IsSuccessStatusCode)
            throw new SyncTransportException("The sync service did not answer.");

        using var document = await SyncResponseBodyReader.ReadJsonAsync(response,
            SyncResponseLimits.PageJsonBytes, cancellationToken).ConfigureAwait(false);
        return ReadPage(document.RootElement, since);
    }

    private static SyncChangePage ReadPage(JsonElement root, long since)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Malformed();

        var storeVersion = Position(Property(root, "storeVersion"));
        if (Property(root, "changes") is not { ValueKind: JsonValueKind.Array } array) throw Malformed();
        if (array.GetArrayLength() > MaximumPage) throw Malformed();
        if (array.GetArrayLength() == 0 && storeVersion != since) throw Malformed();

        var changes = new List<SyncChange>(array.GetArrayLength());
        var previous = since;
        foreach (var element in array.EnumerateArray())
        {
            var change = ReadChange(element);

            // The history is ordered and contiguous by construction. Out of order, repeated or
            // behind the cursor means this is not the sequence it claims to be.
            if (previous == long.MaxValue || change.StoreVersion != previous + 1 || change.StoreVersion > storeVersion) throw Malformed();
            previous = change.StoreVersion;
            changes.Add(change);
        }

        return new SyncChangePage(storeVersion, changes);
    }

    private static SyncChange ReadChange(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) throw Malformed();

        var recordType = Text(Property(element, "recordType")) switch
        {
            "entries" => SyncRecordType.Entry,
            "notes" => SyncRecordType.Note,
            "documents" => SyncRecordType.Document,
            _ => throw Malformed()
        };

        if (Text(Property(element, "recordId")) is not { } rawId
            || !Guid.TryParseExact(rawId, "D", out var recordId)
            || recordId == Guid.Empty)
            throw Malformed();

        if (Property(element, "isDeleted") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } deleted)
            throw Malformed();

        var storeVersion = Position(Property(element, "storeVersion"));
        if (storeVersion < 1) throw Malformed();

        if (!VaultRecordRevision.TryParse(Text(Property(element, "revision")), out var revision))
            throw Malformed();

        var envelope = Property(element, "envelope");
        if (deleted.GetBoolean())
        {
            if (envelope is { ValueKind: not JsonValueKind.Null }) throw Malformed();
            return new SyncChange(storeVersion, recordType, recordId, revision, true);
        }

        // Histórias anteriores à migração do Server não têm o campo. Não são interpretadas como
        // ciphertext actual: o coordenador pede ressincronização completa antes de as aplicar.
        if (envelope is null or { ValueKind: JsonValueKind.Null })
            return new SyncChange(storeVersion, recordType, recordId, revision, false);
        if (Text(envelope) is not { } text || DecodeEnvelope(text, SyncEnvelopeLimits.For(recordType)) is not { } bytes)
            throw Malformed();
        return new SyncChange(storeVersion, recordType, recordId, revision, false, bytes);
    }

    /// <summary>
    /// Uma posição, transportada como texto decimal canónico pela mesma razão que a revisão: o
    /// intervalo de uma revisão chega a 2^62 e um número JSON só é exato até 2^53-1, portanto o
    /// contrato usa texto dos dois lados em vez de dois formatos.
    /// </summary>
    private static long Position(JsonElement? element)
    {
        if (Text(element) is not { Length: > 0 and <= 19 } text) throw Malformed();
        if (text.Length > 1 && text[0] == '0') throw Malformed();
        foreach (var character in text)
        {
            if (character is < '0' or > '9') throw Malformed();
        }

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : throw Malformed();
    }

    private static JsonElement? Property(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value : null;

    /// <summary>
    /// O texto de uma propriedade, ou <c>null</c> se não for texto. <c>GetString()</c> lançaria
    /// <see cref="InvalidOperationException"/> sobre um número, e uma exceção dessas atravessaria a
    /// fronteira do transporte em vez de ser uma recusa.
    /// </summary>
    private static string? Text(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static byte[]? DecodeEnvelope(string value, int maximumBytes)
    {
        if (value.Length == 0 || value.Length > ((maximumBytes + 2L) / 3L * 4L) || value.Length % 4 == 1
            || value.Any(character => !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z'
                or >= '0' and <= '9' or '-' or '_')))
            return null;
        try
        {
            var bytes = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/')
                + new string('=', (4 - value.Length % 4) % 4));
            return bytes.Length is > 0 && bytes.Length <= maximumBytes
                && Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') == value
                ? bytes : null;
        }
        catch (FormatException) { return null; }
    }

    private static SyncTransportException Malformed() =>
        new("The sync service answered with something else.");
}
