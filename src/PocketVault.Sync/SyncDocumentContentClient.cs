// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PocketVault.Application.Vaults;
using PocketVault.Core.Documents;

namespace PocketVault.Sync;

/// <summary>Transporte opaco dos blocos já cifrados de um documento.</summary>
/// <remarks>Não abre um <c>.pvdoc</c>, não conhece a VEK e não decifra cabeçalho nem blocos.</remarks>
public sealed class SyncDocumentContentClient(HttpClient client) : IDocumentContentSyncGateway
{
    private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));

    public Task BeginAsync(Guid vaultId, Guid contentId, int totalChunks, long totalContentBytes,
        Guid idempotencyKey, CancellationToken cancellationToken = default) =>
        SendJsonAsync(HttpMethod.Post, Path(vaultId, contentId), new { totalChunks, totalContentBytes }, idempotencyKey,
            totalChunks is < 1 or > 250 || totalContentBytes < 1 ? "The document content dimensions are invalid." : null,
            cancellationToken);

    public async Task UploadChunkAsync(Guid vaultId, Guid contentId, int index, ReadOnlyMemory<byte> ciphertext,
        CancellationToken cancellationToken = default)
    {
        Require(vaultId, contentId);
        if (index < 0 || ciphertext.IsEmpty) throw new ArgumentOutOfRangeException(nameof(ciphertext));
        using var content = new ByteArrayContent(ciphertext.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await _client.PutAsync($"{Path(vaultId, contentId)}/chunks/{index}", content, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new SyncTransportException("The sync session is not authorised for this vault.");
        if (response.StatusCode == HttpStatusCode.Conflict) throw new SyncDocumentContentConflictException();
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.Created))
            throw new SyncTransportException("The sync service did not answer.");
    }

    public Task CommitAsync(Guid vaultId, Guid contentId, ReadOnlyMemory<byte> encryptedHeader, Guid idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (encryptedHeader.IsEmpty) throw new ArgumentOutOfRangeException(nameof(encryptedHeader));
        return SendJsonAsync(HttpMethod.Post, $"{Path(vaultId, contentId)}/commit",
            new { header = Base64Url(encryptedHeader.Span) }, idempotencyKey, null, cancellationToken);
    }

    public async Task<DocumentContentSyncMetadata> ReadMetadataAsync(Guid vaultId, Guid contentId,
        CancellationToken cancellationToken = default)
    {
        Require(vaultId, contentId);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path(vaultId, contentId));
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new DocumentContentRemoteMissingException();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new SyncTransportException("The sync session is not authorised for this vault.");
        if (!response.IsSuccessStatusCode) throw new SyncTransportException("The sync service did not answer.");
        using var json = await SyncResponseBodyReader.ReadJsonAsync(response,
            SyncResponseLimits.DocumentMetadataJsonBytes, cancellationToken).ConfigureAwait(false);
        try
        {
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new SyncTransportException("The sync service answered with something else.");
            var chunks = Number(root, "totalChunks");
            var bytes = Number(root, "totalContentBytes");
            var rawHeader = Text(root, "header");
            if (Text(root, "state") == "uploading")
                throw new DocumentContentRemoteUploadPendingException();
            if (Text(root, "state") != "committed"
                || chunks is not { } || chunks < 1 || chunks > 250 || bytes is not { } || bytes < 1
                || rawHeader is null || !TryBase64Url(rawHeader, out var header))
                throw new SyncTransportException("The sync service answered with something else.");
            return new DocumentContentSyncMetadata(chunks.Value, bytes.Value, header);
        }
        catch (JsonException) { throw new SyncTransportException("The sync service answered with something else."); }
    }

    public async Task<byte[]> DownloadChunkAsync(Guid vaultId, Guid contentId, int index,
        CancellationToken cancellationToken = default)
    {
        Require(vaultId, contentId);
        if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Path(vaultId, contentId)}/chunks/{index}");
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new SyncTransportException("The sync session is not authorised for this vault.");
        if (!response.IsSuccessStatusCode)
            throw new SyncTransportException("The sync service did not answer.");
        return await SyncResponseBodyReader.ReadBytesAsync(response, SyncResponseLimits.DocumentChunkBytes,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task SendJsonAsync(HttpMethod method, string path, object payload, Guid idempotencyKey,
        string? invalid, CancellationToken cancellationToken)
    {
        if (invalid is not null) throw new ArgumentOutOfRangeException(nameof(payload), invalid);
        if (idempotencyKey == Guid.Empty) throw new ArgumentException("An idempotency key is required.", nameof(idempotencyKey));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        try
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = new ByteArrayContent(bytes)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            request.Headers.Add("Idempotency-Key", idempotencyKey.ToString("D"));
            using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
                throw new SyncTransportException("The sync session is not authorised for this vault.");
            if (response.StatusCode == HttpStatusCode.Conflict) throw new SyncDocumentContentConflictException();
            if (!response.IsSuccessStatusCode) throw new SyncTransportException("The sync service did not answer.");
        }
        finally { Array.Clear(bytes); }
    }

    private static string Path(Guid vaultId, Guid contentId)
    {
        Require(vaultId, contentId);
        return $"api/vaults/{vaultId:D}/documents/{contentId:D}";
    }

    private static void Require(Guid vaultId, Guid contentId)
    {
        if (vaultId == Guid.Empty || contentId == Guid.Empty) throw new ArgumentException("Document identifiers are required.");
    }

    private static string Base64Url(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string? Text(JsonElement root, string property) => root.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static int? Number(JsonElement root, string property) => root.TryGetProperty(property, out var value)
        && value.TryGetInt32(out var number) ? number : null;
    private static bool TryBase64Url(string value, out byte[] bytes)
    {
        bytes = [];
        if (value.Length == 0 || value.Length % 4 == 1 || value.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))) return false;
        try { bytes = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4)); return Base64Url(bytes) == value; }
        catch (FormatException) { return false; }
    }
}

/// <summary>O conteúdo já existe no Server com bytes ou estado incompatíveis.</summary>
public sealed class SyncDocumentContentConflictException : Exception
{
    public SyncDocumentContentConflictException() : base("The document content conflicts with the server state.") { }
}
