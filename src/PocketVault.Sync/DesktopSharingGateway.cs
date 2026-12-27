// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketVault.Application.Accounts;
using PocketVault.Application.Sharing;
using PocketVault.Core.Sharing;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>
/// Transporte da partilha direta (ADR-0100) pelas rotas <c>/api/account/desktop/sharing</c>: bearer da conta com o âmbito de partilha,
/// só HTTPS para o servidor configurado, sem cookies. Só transporta bytes opacos; nunca regista corpos, chaves nem códigos.
/// </summary>
public sealed class DesktopSharingGateway : IDesktopSharingGateway, IDisposable
{
    private const string Root = "/api/account/desktop/sharing";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };
    private readonly IDesktopServerEndpointStore _endpoints;
    private readonly HttpClient _http;

    public DesktopSharingGateway(IDesktopServerEndpointStore endpoints) : this(endpoints, new HttpClientHandler { AllowAutoRedirect = false }) { }

    public DesktopSharingGateway(IDesktopServerEndpointStore endpoints, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(handler);
        _endpoints = endpoints;
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 96 * 1024 * 1024 };
    }

    public void Dispose() => _http.Dispose();

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string path, DesktopAccountCredential credential, CancellationToken ct, object? body = null)
    {
        var endpoint = await _endpoints.LoadAsync(ct).ConfigureAwait(false);
        if (endpoint is null || endpoint.Address.Scheme != Uri.UriSchemeHttps || endpoint.Address.AbsolutePath != "/" || endpoint.Address.Query.Length != 0 || endpoint.Address.Fragment.Length != 0)
            throw new AccountGatewayUnavailableException();
        var origin = new Uri(endpoint.Address.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute);
        if (credential.IssuerOrigin is not null && credential.IssuerOrigin != origin) throw new AccountGatewayUnavailableException();
        var request = new HttpRequestMessage(method, new Uri(origin, Root + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.AccessToken);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        // O servidor só aceita as versões que confirmam o cofre da conta e não enviam notas.
        request.Headers.Add("X-PocketVault-Sharing-Client", "2");
        if (body is not null) request.Content = JsonContent.Create(body, options: Options);
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, DesktopAccountCredential credential, CancellationToken ct, object? body = null)
    {
        try
        {
            using var request = await RequestAsync(method, path, credential, ct, body).ConfigureAwait(false);
            var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { response.Dispose(); throw new AccountCredentialRejectedException(); }
            return response;
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    private async Task<T?> ReadAsync<T>(string path, DesktopAccountCredential credential, CancellationToken ct) where T : class
    {
        using var response = await SendAsync(HttpMethod.Get, path, credential, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw new AccountGatewayUnavailableException();
        try { return await response.Content.ReadFromJsonAsync<T>(Options, ct).ConfigureAwait(false); }
        catch (JsonException) { throw new AccountGatewayUnavailableException(); }
    }

    private async Task<bool> ActAsync(HttpMethod method, string path, DesktopAccountCredential credential, CancellationToken ct)
    {
        using var response = await SendAsync(method, path, credential, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent) return true;
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        throw new AccountGatewayUnavailableException();
    }

    private static byte[] Bytes(string? value) => value is null ? throw new AccountGatewayUnavailableException() : Convert.FromBase64String(value);
    private static string B64(byte[] value) => Convert.ToBase64String(value);

    /// <summary>Sonda da funcionalidade: com <c>PocketVault:Sharing:Enabled=false</c> as rotas não existem (404), o que não é uma falha do serviço.</summary>
    public async Task<Guid> GetAccountAsync(DesktopAccountCredential credential, CancellationToken ct) =>
        (await ReadAsync<MeDto>("/me", credential, ct).ConfigureAwait(false))?.AccountId ?? throw new SharingException("sharing-disabled");

    public async Task<Guid?> GetAccountVaultAsync(DesktopAccountCredential credential, CancellationToken ct) =>
        (await ReadAsync<VaultDto>("/vault", credential, ct).ConfigureAwait(false))?.VaultId;

    public async Task<RemoteOwnIdentity?> GetOwnIdentityAsync(DesktopAccountCredential credential, CancellationToken ct)
    {
        var dto = await ReadAsync<IdentityDto>("/identity", credential, ct).ConfigureAwait(false);
        return dto is null ? null : new RemoteOwnIdentity(Parse(dto), dto.WrappedPrivate is null ? null : Bytes(dto.WrappedPrivate));
    }

    private static SharingPublicIdentity Parse(IdentityDto dto) => new(dto.AccountId, dto.KeyVersion, Bytes(dto.SigningPublicKey), Bytes(dto.EncapsulationPublicKey), Bytes(dto.SelfSignature));

    public async Task<bool> PutIdentityAsync(DesktopAccountCredential credential, SharingPublicIdentity identity, byte[] wrappedPrivate, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Put, "/identity", credential, ct, new
        {
            signingPublicKey = B64(identity.SigningPublicKey), encapsulationPublicKey = B64(identity.EncapsulationPublicKey), keyVersion = identity.KeyVersion,
            selfSignature = B64(identity.SelfSignature), wrappedPrivate = B64(wrappedPrivate)
        }).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent) return true;
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        throw new AccountGatewayUnavailableException();
    }

    public async Task<SharingPublicIdentity?> GetContactAsync(DesktopAccountCredential credential, Guid accountId, CancellationToken ct) =>
        await ReadAsync<IdentityDto>($"/contacts/{accountId}", credential, ct).ConfigureAwait(false) is { } dto ? Parse(dto) : null;

    public async Task<CreateShareResult> CreateShareAsync(DesktopAccountCredential credential, ShareEnvelope envelope, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, "/shares", credential, ct, new
        {
            shareId = envelope.ShareId, recipientAccountId = envelope.RecipientAccountId, itemType = (byte)envelope.ItemType, itemVersion = envelope.ItemVersion,
            ownerKeyVersion = envelope.OwnerKeyVersion, recipientKeyVersion = envelope.RecipientKeyVersion, enc = B64(envelope.Enc), wrappedItemKey = B64(envelope.WrappedItemKey),
            nonce = B64(envelope.Nonce), payload = B64(envelope.Payload), signature = B64(envelope.Signature),
            expiresUtc = envelope.ExpiresUnixSeconds == 0 ? (DateTimeOffset?)null : DateTimeOffset.FromUnixTimeSeconds(envelope.ExpiresUnixSeconds)
        }).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case HttpStatusCode.Created: return CreateShareResult.Created;
            case HttpStatusCode.NotFound: return CreateShareResult.RecipientUnavailable;
            case HttpStatusCode.RequestEntityTooLarge: return CreateShareResult.StorageQuotaExceeded;
            case HttpStatusCode.Conflict:
                var error = await response.Content.ReadFromJsonAsync<ErrorDto>(Options, ct).ConfigureAwait(false);
                return error?.Error == "sent-limit-reached" ? CreateShareResult.SentLimitReached : CreateShareResult.Conflict;
            default: throw new AccountGatewayUnavailableException();
        }
    }

    public async Task<IReadOnlyList<RemoteSentShare>> ListSentAsync(DesktopAccountCredential credential, CancellationToken ct) =>
        (await ReadAsync<List<SentDto>>("/shares/sent", credential, ct).ConfigureAwait(false) ?? [])
            .Select(s => new RemoteSentShare(s.ShareId, s.RecipientAccountId, s.ItemType, s.ItemVersion, s.State, s.CreatedUtc, s.ExpiresUtc, s.RevokedUtc, s.AcceptedUtc)).ToList();

    public async Task<IReadOnlyList<RemoteReceivedShare>> ListReceivedAsync(DesktopAccountCredential credential, CancellationToken ct) =>
        (await ReadAsync<List<ReceivedDto>>("/shares/received", credential, ct).ConfigureAwait(false) ?? []).Select(s => new RemoteReceivedShare(
            new ShareEnvelope(s.Format, s.ShareId, s.OwnerAccountId, Guid.Empty, (ShareItemType)s.ItemType, s.ItemVersion, Bytes(s.Enc), Bytes(s.WrappedItemKey), Bytes(s.Nonce), Bytes(s.Payload), Bytes(s.Signature),
                s.OwnerKeyVersion, s.RecipientKeyVersion, s.ExpiresUtc?.ToUnixTimeSeconds() ?? 0), s.CreatedUtc, s.ExpiresUtc, s.AcceptedUtc)).ToList();

    public Task<bool> RevokeAsync(DesktopAccountCredential credential, Guid shareId, CancellationToken ct) => ActAsync(HttpMethod.Delete, $"/shares/{shareId}", credential, ct);
    public Task<bool> DeclineAsync(DesktopAccountCredential credential, Guid shareId, CancellationToken ct) => ActAsync(HttpMethod.Delete, $"/shares/received/{shareId}", credential, ct);
    public Task<bool> AcceptAsync(DesktopAccountCredential credential, Guid shareId, CancellationToken ct) => ActAsync(HttpMethod.Post, $"/shares/received/{shareId}/accept", credential, ct);
    public async Task<IReadOnlyList<Guid>> ListBlockedAsync(DesktopAccountCredential credential, CancellationToken ct) =>
        (await ReadAsync<List<BlockDto>>("/blocks", credential, ct).ConfigureAwait(false) ?? []).Select(b => b.AccountId).ToList();
    public Task<bool> BlockAsync(DesktopAccountCredential credential, Guid senderAccountId, CancellationToken ct) => ActAsync(HttpMethod.Put, $"/blocks/{senderAccountId}", credential, ct);
    public Task<bool> UnblockAsync(DesktopAccountCredential credential, Guid senderAccountId, CancellationToken ct) => ActAsync(HttpMethod.Delete, $"/blocks/{senderAccountId}", credential, ct);

    private sealed record MeDto(Guid AccountId);
    private sealed record VaultDto(Guid VaultId);
    private sealed record ErrorDto(string? Error);
    private sealed record BlockDto(Guid AccountId);
    private sealed record IdentityDto(Guid AccountId, string SigningPublicKey, string EncapsulationPublicKey, int KeyVersion, string SelfSignature, string? WrappedPrivate);
    private sealed record SentDto(Guid ShareId, Guid RecipientAccountId, byte ItemType, int ItemVersion, string State, DateTimeOffset CreatedUtc, DateTimeOffset? ExpiresUtc, DateTimeOffset? RevokedUtc, DateTimeOffset? AcceptedUtc);
    private sealed record ReceivedDto(Guid ShareId, Guid OwnerAccountId, byte ItemType, int ItemVersion, byte Format, int OwnerKeyVersion, int RecipientKeyVersion,
        string Enc, string WrappedItemKey, string Nonce, string Payload, string Signature, DateTimeOffset CreatedUtc, DateTimeOffset? ExpiresUtc, DateTimeOffset? AcceptedUtc);
}
