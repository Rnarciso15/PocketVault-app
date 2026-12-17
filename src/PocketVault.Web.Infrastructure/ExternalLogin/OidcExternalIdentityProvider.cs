// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.ExternalLogin;

namespace PocketVault.Web.Infrastructure.ExternalLogin;

/// <summary>
/// Cliente OIDC (código de autorização + PKCE) com destinos fixos no código: nenhum URL vem do cliente nem da configuração.
/// Pede o mínimo (só <c>sub</c>): sem email, nome nem perfil. O <c>id_token</c> vem da troca direta por TLS (ver
/// <see cref="ExternalIdTokenValidator"/>).
/// </summary>
public abstract class OidcExternalIdentityProvider(HttpClient http, IOptions<ExternalLoginOptions> options, TimeProvider time,
    ILogger logger) : IExternalIdentityProvider
{
    private const int MaximumResponseBytes = 64 * 1024;
    protected ExternalLoginOptions Options { get; } = options.Value;
    protected TimeProvider Time { get; } = time;

    public abstract ExternalProvider Provider { get; }
    public abstract bool IsConfigured { get; }
    protected abstract string AuthorizationEndpoint { get; }
    protected abstract string TokenEndpoint { get; }
    protected abstract string ClientId { get; }
    protected abstract IReadOnlyCollection<string> Issuers { get; }
    protected abstract string? Scope { get; }
    protected abstract string BuildClientSecret();
    protected virtual IEnumerable<KeyValuePair<string, string>> ExtraAuthorizationParameters => [];

    public string BuildAuthorizationUrl(string redirectUri, string state, string nonce, string codeChallenge)
    {
        var parameters = new List<KeyValuePair<string, string>>
        {
            new("response_type", "code"), new("client_id", ClientId), new("redirect_uri", redirectUri), new("state", state),
            new("nonce", nonce), new("code_challenge", codeChallenge), new("code_challenge_method", "S256")
        };
        if (Scope is not null) parameters.Add(new("scope", Scope));
        parameters.AddRange(ExtraAuthorizationParameters);
        return AuthorizationEndpoint + "?" + string.Join('&', parameters.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    }

    public async Task<string?> ExchangeForSubjectAsync(string code, string redirectUri, string codeVerifier, string nonce, CancellationToken cancellationToken)
    {
        if (!IsConfigured || string.IsNullOrEmpty(code) || code.Length > 2048) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
            {
                Content = new FormUrlEncodedContent(
                [
                    new("grant_type", "authorization_code"), new("code", code), new("redirect_uri", redirectUri),
                    new("client_id", ClientId), new("client_secret", BuildClientSecret()), new("code_verifier", codeVerifier)
                ])
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaximumResponseBytes) return null;
                buffer.Write(chunk, 0, read);
            }
            using var document = JsonDocument.Parse(buffer.ToArray());
            var idToken = document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("id_token", out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return ExternalIdTokenValidator.ValidateAndGetSubject(idToken, Issuers, ClientId, nonce, Time.GetUtcNow());
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or CryptographicException or IOException)
        {
            // Só o tipo: nada do pedido, da resposta nem do código entra no registo.
            logger.LogWarning("A troca com o fornecedor de identidade falhou. Fornecedor={Provider} Tipo={ExceptionType}", Provider, exception.GetType().Name);
            return null;
        }
    }
}

public sealed class GoogleExternalIdentityProvider(HttpClient http, IOptions<ExternalLoginOptions> options, TimeProvider time,
    ILogger<GoogleExternalIdentityProvider> logger) : OidcExternalIdentityProvider(http, options, time, logger)
{
    public override ExternalProvider Provider => ExternalProvider.Google;
    public override bool IsConfigured => !string.IsNullOrWhiteSpace(Options.Google.ClientId) && !string.IsNullOrWhiteSpace(Options.Google.ClientSecret)
        && Options.RedirectUri(ExternalProvider.Google) is not null;
    protected override string AuthorizationEndpoint => "https://accounts.google.com/o/oauth2/v2/auth";
    protected override string TokenEndpoint => "https://oauth2.googleapis.com/token";
    protected override string ClientId => Options.Google.ClientId ?? "";
    protected override IReadOnlyCollection<string> Issuers { get; } = ["https://accounts.google.com", "accounts.google.com"];
    protected override string? Scope => "openid";
    protected override string BuildClientSecret() => Options.Google.ClientSecret ?? "";
    protected override IEnumerable<KeyValuePair<string, string>> ExtraAuthorizationParameters => [new("prompt", "select_account")];
}
