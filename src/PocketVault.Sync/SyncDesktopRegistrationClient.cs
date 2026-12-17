// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>Adaptador HTTPS do registo explícito de uma instalação Desktop.</summary>
/// <remarks>
/// Autoriza-se com o token de dispositivo da ligação da conta (cabeçalho <c>Authorization: Bearer</c>), que é o que diz ao
/// servidor de que conta se trata; o código TOTP segue no corpo como segundo fator. Não envia email nem password da conta,
/// não recebe nem envia cookies, não segue redirects e não repete o pedido: o código TOTP é de uso único. Os corpos de erro
/// nunca são lidos, para não fazer chegar informação remota às mensagens locais. O estado HTTP distingue as duas recusas:
/// 401 é a ligação à conta (token) e 403 é o código ou o cofre.
/// </remarks>
public sealed class SyncDesktopRegistrationClient : IDesktopSyncRegistrationGateway, IDesktopSyncClientCleanupGateway, IDisposable
{
    private readonly HttpClient _client;

    public SyncDesktopRegistrationClient(Uri serverBaseAddress, HttpMessageHandler? transport = null)
    {
        ArgumentNullException.ThrowIfNull(serverBaseAddress);
        if (!serverBaseAddress.IsAbsoluteUri || serverBaseAddress.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("A sync endpoint must use HTTPS.", nameof(serverBaseAddress));
        _client = new HttpClient(transport ?? new HttpClientHandler { AllowAutoRedirect = false }, disposeHandler: true)
        {
            BaseAddress = serverBaseAddress,
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public async Task<DesktopSyncRegistration> RegisterAsync(DesktopSyncRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            vaultId = request.VaultId,
            clientId = request.ClientId,
            displayName = request.DisplayName,
            code = request.Code
        });
        try
        {
            using var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/desktop/register") { Content = content };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.AccountAccessToken);
            using var response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new SyncRegistrationLockedException();
            if (response.StatusCode == HttpStatusCode.Conflict) throw new SyncRegistrationDeviceLimitException();
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new SyncAccountLinkRejectedException();
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                throw new SyncRegistrationRejectedException();
            if (response.StatusCode != HttpStatusCode.Created) throw new SyncTransportException("The sync service did not answer.");

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await ParseAsync(stream, request.ClientId, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    /// <summary>
    /// Pede ao servidor que retire uma instalação deixada a meio (criada, mas nunca guardada neste computador), com o
    /// mesmo token de dispositivo do registo. Melhor esforço: o servidor aceita este pedido com o token de dispositivo da mesma
    /// conta desde 2026-11-18 (M4; o cliente tem de ser do mesmo dispositivo), além da sessão Web. Um servidor mais antigo
    /// responde 401 e nada acontece. Sem corpo, sem ler a resposta e sem seguir redirects. 204 (retirada) e 404 (já não existe)
    /// contam como sucesso; qualquer outra resposta é um <see cref="SyncTransportException"/> que o chamador ignora.
    /// </summary>
    public async Task RevokeClientAsync(Guid clientId, string accountAccessToken, CancellationToken cancellationToken = default)
    {
        if (clientId == Guid.Empty || string.IsNullOrEmpty(accountAccessToken)
            || accountAccessToken.Any(character => character is < '!' or > '~'))
            throw new ArgumentException("O pedido de limpeza do registo Desktop é inválido.");
        using var message = new HttpRequestMessage(HttpMethod.Delete,
            "api/auth/desktop/clients/" + clientId.ToString("D", CultureInfo.InvariantCulture));
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountAccessToken);
        using var response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.NoContent or HttpStatusCode.NotFound))
            throw new SyncTransportException("The sync service did not remove the client.");
    }

    private static async Task<DesktopSyncRegistration> ParseAsync(Stream stream, Guid requestedClientId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(stream, default, cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Any(property => property.Name is not
                ("clientId" or "token" or "expiresUtc"))) throw new SyncRegistrationProtocolException();
            if (!Guid.TryParseExact(Text(root, "clientId"), "D", out var clientId) || clientId != requestedClientId
                || Text(root, "token") is not { } rawToken
                || !DateTimeOffset.TryParse(Text(root, "expiresUtc"), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var expiresUtc) || expiresUtc.Offset != TimeSpan.Zero)
                throw new SyncRegistrationProtocolException();
            var token = Encoding.ASCII.GetBytes(rawToken);
            try { return new DesktopSyncRegistration(clientId, token, expiresUtc); }
            catch (ArgumentException) { CryptographicOperations.ZeroMemory(token); throw new SyncRegistrationProtocolException(); }
        }
        catch (JsonException) { throw new SyncRegistrationProtocolException(); }
    }

    private static string? Text(JsonElement root, string name) => root.TryGetProperty(name, out var property)
        && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    public void Dispose() => _client.Dispose();
}

/// <summary>O código TOTP foi recusado ou a conta não pode registar o cofre pedido (o servidor não diz qual dos dois).</summary>
public sealed class SyncRegistrationRejectedException : Exception, ISyncRegistrationRefusal
{
    public SyncRegistrationRejectedException() : base("The sync registration was rejected.") { }
}

/// <summary>A conta já tem o máximo de instalações Desktop ligadas.</summary>
public sealed class SyncRegistrationDeviceLimitException : Exception, ISyncRegistrationRefusal
{
    public SyncRegistrationDeviceLimitException() : base("The account reached its maximum number of Desktop installations.") { }
}

/// <summary>O Server aplicou o limite de tentativas TOTP ao registo Desktop.</summary>
public sealed class SyncRegistrationLockedException : Exception, ISyncRegistrationRefusal
{
    public SyncRegistrationLockedException() : base("The sync registration is temporarily locked.") { }
}
