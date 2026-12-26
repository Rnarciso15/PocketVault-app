// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketVault.Application.Accounts;
using PocketVault.Core.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>Transporte account/device separado do transporte de sync do cofre.</summary>
public sealed class DesktopAccountGateway : IDesktopAccountGateway, IDesktopAccountProfilePhotoGateway, IDesktopAccountSharingLinkGateway, IDesktopFamilyAvatarGateway, IDisposable
{
    private static readonly TimeSpan DefaultCallbackLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CallbackRequestLifetime = TimeSpan.FromSeconds(2);
    private const int MaximumCallbackLineBytes = 4096;
    private const int MaximumCallbackHeaderBytes = 16 * 1024;
    private const int MaximumJsonResponseBytes = 16 * 1024;
    private static readonly JsonSerializerOptions JsonResponseOptions = new(JsonSerializerDefaults.Web);
    private readonly IDesktopServerEndpointStore _endpoints;
    private readonly HttpClient _http;
    private readonly Action<Uri> _openBrowser;
    private readonly TimeSpan _callbackLifetime;

    public DesktopAccountGateway(IDesktopServerEndpointStore endpoints)
        : this(endpoints, CreateDefaultHttpMessageHandler(), OpenBrowser, DefaultCallbackLifetime)
    {
    }

    internal static HttpClientHandler CreateDefaultHttpMessageHandler() => new() { AllowAutoRedirect = false };

    public DesktopAccountGateway(IDesktopServerEndpointStore endpoints, HttpMessageHandler handler,
        Action<Uri> openBrowser, TimeSpan callbackLifetime)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(openBrowser);
        if (callbackLifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(callbackLifetime));
        _endpoints = endpoints;
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(15) };
        _openBrowser = openBrowser;
        _callbackLifetime = callbackLifetime;
    }

    public Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken) =>
        LinkAsync(deviceId, deviceName, DesktopAccountProtocol.Scope, cancellationToken);

    public Task<DesktopAccountCredential> LinkWithProfilePhotoWriteAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken) =>
        LinkAsync(deviceId, deviceName, DesktopAccountProtocol.ProfilePhotoWriteScope, cancellationToken);

    /// <summary>Autoriza este dispositivo a gerir a partilha direta entre contas (e, se já tinha, a fotografia).</summary>
    public Task<DesktopAccountCredential> LinkWithSharingAsync(Guid deviceId, string deviceName, bool includeProfilePhoto, CancellationToken cancellationToken) =>
        LinkAsync(deviceId, deviceName, includeProfilePhoto ? DesktopAccountProtocol.ProfilePhotoAndSharingScope : DesktopAccountProtocol.SharingScope, cancellationToken);

    private async Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, string scope, CancellationToken cancellationToken)
    {
        if (deviceId == Guid.Empty || string.IsNullOrWhiteSpace(deviceName) || deviceName.Length > 128)
            throw new ArgumentException("The device identity is invalid.");
        var origin = await LoadOriginAsync(cancellationToken).ConfigureAwait(false);
        var callback = await ReceiveAuthorizationAsync(origin, deviceId, deviceName, scope, cancellationToken).ConfigureAwait(false);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, "/connect/desktop/token"))
            {
                Content = JsonContent.Create(new TokenRequest("authorization_code", callback.Code, DesktopAccountProtocol.ClientId,
                    callback.RedirectUri, callback.State, callback.Verifier, deviceId, scope))
            };
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requestTimeout.CancelAfter(_http.Timeout);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw MapResponseError(response.StatusCode);
            var result = await ReadSmallJsonResponseAsync<TokenResponse>(response, requestTimeout.Token).ConfigureAwait(false);
            if (result is null || result.TokenType != "Bearer" || result.Scope != scope
                || result.DeviceId != deviceId || string.IsNullOrWhiteSpace(result.AccessToken)
                || result.AccessToken.Length != 43 || result.ExpiresAt <= DateTimeOffset.UtcNow)
                throw new AccountGatewayUnavailableException();
            return new DesktopAccountCredential(deviceId, result.AccessToken, result.ExpiresAt, origin);
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (System.ComponentModel.Win32Exception) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    public async Task<DesktopAccountProfile> GetProfileAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                new Uri(await LoadCredentialOriginAsync(credential, cancellationToken).ConfigureAwait(false), "/api/account/desktop/profile"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", credential.AccessToken);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoStore = true };
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requestTimeout.CancelAfter(_http.Timeout);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw MapResponseError(response.StatusCode);
            var profile = await ReadSmallJsonResponseAsync<ProfileResponse>(response, requestTimeout.Token).ConfigureAwait(false);
            if (profile is null || profile.AccountId == Guid.Empty || profile.DeviceId != credential.DeviceId
                || profile.Linked != true || string.IsNullOrWhiteSpace(profile.Email)
                || profile.CreatedUtc == default || profile.ExpiresUtc <= DateTimeOffset.UtcNow)
                throw new AccountGatewayUnavailableException();
            return new DesktopAccountProfile(profile.AccountId, profile.DeviceId, profile.DisplayName, profile.Email,
                profile.EmailVerified, profile.DeviceName ?? Environment.MachineName, profile.CreatedUtc, profile.ExpiresUtc,
                profile.CanWriteProfilePhoto, profile.CanShare);
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    public async Task<DesktopFamilySnapshot> GetFamilyAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                new Uri(await LoadCredentialOriginAsync(credential, cancellationToken).ConfigureAwait(false), "/api/family"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", credential.AccessToken);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoStore = true };
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw MapResponseError(response.StatusCode);
            var family = await ReadSmallJsonResponseAsync<DesktopFamilySnapshot>(response, cancellationToken).ConfigureAwait(false);
            if (!IsValidFamilySnapshot(family)) throw new AccountGatewayUnavailableException();
            return family!;
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    private static async Task<T?> ReadSmallJsonResponseAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > MaximumJsonResponseBytes)
            throw new AccountGatewayUnavailableException();

        var json = new byte[MaximumJsonResponseBytes + 1];
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var length = 0;
            while (length < json.Length)
            {
                var read = await stream.ReadAsync(json.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
            }
            if (length > MaximumJsonResponseBytes) throw new AccountGatewayUnavailableException();
            try { return JsonSerializer.Deserialize<T>(json.AsSpan(0, length), JsonResponseOptions); }
            catch (JsonException) { throw new AccountGatewayUnavailableException(); }
        }
        finally { CryptographicOperations.ZeroMemory(json); }
    }

    public async Task<byte[]?> GetProfilePhotoAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        try
        {
            using var request = await CreatePhotoRequestAsync(HttpMethod.Get, "/api/account/desktop/profile/photo", credential, cancellationToken).ConfigureAwait(false);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw MapResponseError(response.StatusCode);
            if (response.Content.Headers.ContentType?.MediaType != "image/jpeg"
                || response.Content.Headers.ContentLength is > 50_000) throw new AccountGatewayUnavailableException();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var bounded = new MemoryStream(50_001);
            var chunk = new byte[8192];
            byte[] bytes;
            try
            {
                while (bounded.Length <= 50_000)
                {
                    var read = await source.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, 50_001 - (int)bounded.Length)), cancellationToken).ConfigureAwait(false);
                    if (read == 0) break;
                    await bounded.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
                bytes = bounded.ToArray();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(chunk);
                if (bounded.TryGetBuffer(out var buffer)) CryptographicOperations.ZeroMemory(buffer.AsSpan());
            }
            if (bytes.Length > 50_000)
            {
                CryptographicOperations.ZeroMemory(bytes);
                throw new AccountGatewayUnavailableException();
            }
            if (bytes.Length is < 4 or > 50_000 || bytes[0] != 0xff || bytes[1] != 0xd8 || bytes[^2] != 0xff || bytes[^1] != 0xd9)
            {
                CryptographicOperations.ZeroMemory(bytes);
                throw new AccountGatewayUnavailableException();
            }
            return bytes;
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    private const int MaximumFamilyAvatarBytes = 16_384;

    /// <summary>
    /// Avatar de família de um membro, para o titular (bearer de conta, só leitura). Limita o corpo a 16 KiB lidos em blocos,
    /// exige <c>image/jpeg</c> e a assinatura SOI/EOI; qualquer outra coisa é «serviço indisponível» e nunca chega à UI.
    /// </summary>
    public async Task<byte[]?> GetFamilyMemberAvatarAsync(DesktopAccountCredential credential, Guid membershipId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (membershipId == Guid.Empty) throw new ArgumentException("A pertença é inválida.", nameof(membershipId));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                new Uri(await LoadCredentialOriginAsync(credential, cancellationToken).ConfigureAwait(false), $"/api/family/members/{membershipId:D}/avatar"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", credential.AccessToken);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoStore = true };
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw MapResponseError(response.StatusCode);
            if (response.Content.Headers.ContentType?.MediaType != "image/jpeg"
                || response.Content.Headers.ContentLength is > MaximumFamilyAvatarBytes) throw new AccountGatewayUnavailableException();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var chunk = new byte[4096];
            using var bounded = new MemoryStream();
            byte[] bytes;
            try
            {
                while (bounded.Length <= MaximumFamilyAvatarBytes)
                {
                    var read = await source.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, MaximumFamilyAvatarBytes + 1 - bounded.Length)), cancellationToken).ConfigureAwait(false);
                    if (read == 0) break;
                    await bounded.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
                bytes = bounded.ToArray();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(chunk);
                if (bounded.TryGetBuffer(out var buffer)) CryptographicOperations.ZeroMemory(buffer.AsSpan());
            }
            if (bytes.Length is < 4 or > MaximumFamilyAvatarBytes || bytes[0] != 0xff || bytes[1] != 0xd8 || bytes[^2] != 0xff || bytes[^1] != 0xd9)
            {
                CryptographicOperations.ZeroMemory(bytes);
                throw new AccountGatewayUnavailableException();
            }
            return bytes;
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    private static bool IsValidFamilySnapshot(DesktopFamilySnapshot? family)
    {
        if (family is null || family.Members is null || family.PendingInvitations is null
            || family.Role is not ("none" or "holder" or "member")
            || family.Members.Any(member => member.MembershipId == Guid.Empty || member.Role is not ("holder" or "member")
                || member.UsedBytes < 0 || member.CapBytes < 0)
            || family.Members.Select(member => member.MembershipId).Distinct().Count() != family.Members.Count
            || family.PendingInvitations.Any(invite => invite.Id == Guid.Empty)) return false;
        if (family.Role == "none")
            return family.FamilyId is null && family.Seats is null && family.PoolQuotaBytes is null
                && family.Members.Count == 0 && family.PendingInvitations.Count == 0;
        if (family.FamilyId is not Guid familyId || familyId == Guid.Empty || family.Seats is not > 0
            || family.PoolQuotaBytes is not > 0 || family.Members.Count == 0) return false;
        return family.Role == "holder"
            ? family.Members.Count(member => member.Role == "holder") == 1
            : family.Members.Count == 1 && family.Members[0].Role == "member";
    }

    public async Task ReplaceProfilePhotoAsync(DesktopAccountCredential credential, byte[] image, CancellationToken cancellationToken)
    {
        if (image.Length is < 1 or > 2 * 1024 * 1024) throw new AccountGatewayUnavailableException();
        try
        {
            using var request = await CreatePhotoRequestAsync(HttpMethod.Put, "/api/account/desktop/profile/photo", credential, cancellationToken).ConfigureAwait(false);
            request.Content = new ByteArrayContent(image);
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return;
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
                throw new AccountProfilePhotoRejectedException("O ficheiro não foi aceite. Escolhe um JPEG ou PNG dentro dos limites indicados.");
            if (response.StatusCode == HttpStatusCode.Forbidden) throw new AccountProfilePhotoPermissionRequiredException();
            throw MapResponseError(response.StatusCode);
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    public async Task RemoveProfilePhotoAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        try
        {
            using var request = await CreatePhotoRequestAsync(HttpMethod.Delete, "/api/account/desktop/profile/photo", credential, cancellationToken).ConfigureAwait(false);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return;
            if (response.StatusCode == HttpStatusCode.Forbidden) throw new AccountProfilePhotoPermissionRequiredException();
            throw MapResponseError(response.StatusCode);
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    private async Task<HttpRequestMessage> CreatePhotoRequestAsync(HttpMethod method, string path,
        DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(method, new Uri(await LoadCredentialOriginAsync(credential, cancellationToken).ConfigureAwait(false), path));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", credential.AccessToken);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoStore = true };
        return request;
    }

    public async Task RevokeAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete,
                new Uri(await LoadCredentialOriginAsync(credential, cancellationToken).ConfigureAwait(false), "/api/account/desktop/device"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", credential.AccessToken);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return;
            throw MapResponseError(response.StatusCode);
        }
        catch (HttpRequestException) { throw new AccountGatewayUnavailableException(); }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { throw new AccountGatewayUnavailableException(); }
    }

    private async Task<Uri> LoadCredentialOriginAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
    {
        var origin = await LoadOriginAsync(cancellationToken).ConfigureAwait(false);
        if (credential.IssuerOrigin is not null && credential.IssuerOrigin != origin)
            throw new AccountGatewayUnavailableException();
        return origin;
    }

    private async Task<Uri> LoadOriginAsync(CancellationToken cancellationToken)
    {
        var endpoint = await _endpoints.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (endpoint is null || endpoint.Address.Scheme != Uri.UriSchemeHttps || endpoint.Address.AbsolutePath != "/"
            || endpoint.Address.Query.Length != 0 || endpoint.Address.Fragment.Length != 0)
            throw new AccountGatewayUnavailableException();
        return new Uri(endpoint.Address.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute);
    }

    private async Task<AuthorizationCallback> ReceiveAuthorizationAsync(Uri origin, Guid deviceId,
        string deviceName, string scope, CancellationToken cancellationToken)
    {
        var stateBytes = RandomNumberGenerator.GetBytes(32);
        var verifierBytes = RandomNumberGenerator.GetBytes(32);
        var state = Encode(stateBytes);
        var verifier = Encode(verifierBytes);
        var challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        var challenge = Encode(challengeBytes);
        CryptographicOperations.ZeroMemory(stateBytes);
        CryptographicOperations.ZeroMemory(verifierBytes);
        CryptographicOperations.ZeroMemory(challengeBytes);

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Server.ExclusiveAddressUse = true;
        listener.Start(1);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var redirectUri = $"http://127.0.0.1:{port}{DesktopAccountProtocol.CallbackPath}";
        var query = string.Join("&", new Dictionary<string, string>
        {
            ["client_id"] = DesktopAccountProtocol.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["scope"] = scope,
            ["device_id"] = deviceId.ToString("D"),
            ["device_name"] = deviceName
        }.Select(pair => Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));
        var authorizeUri = new Uri(origin, "/connect/desktop/authorize?" + query);
        try
        {
            try { _openBrowser(authorizeUri); }
            catch (System.ComponentModel.Win32Exception) { throw new AccountGatewayUnavailableException(); }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_callbackLifetime);
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync(timeout.Token).ConfigureAwait(false);
                    CallbackResult? result;
                    using (var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
                    {
                        requestTimeout.CancelAfter(CallbackRequestLifetime);
                        try { result = await ReadCallbackAsync(client, port, requestTimeout.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { continue; }
                    }
                    if (result is null) continue;
                    var expected = Encoding.ASCII.GetBytes(state);
                    var received = Encoding.ASCII.GetBytes(result.State ?? string.Empty);
                    try
                    {
                        if (expected.Length != received.Length || !CryptographicOperations.FixedTimeEquals(expected, received))
                        {
                            await RespondAsync(client, 400, LoopbackOutcome.Failed, timeout.Token).ConfigureAwait(false);
                            continue;
                        }
                    }
                    finally { CryptographicOperations.ZeroMemory(expected); CryptographicOperations.ZeroMemory(received); }
                    await RespondAsync(client, 200, result.Error == "access_denied" ? LoopbackOutcome.Cancelled
                        : result.Error is null && !string.IsNullOrWhiteSpace(result.Code) ? LoopbackOutcome.Linked : LoopbackOutcome.Failed, timeout.Token).ConfigureAwait(false);
                    if (result.Error == "access_denied") throw new AccountAuthorizationCancelledException();
                    if (result.Error is not null || string.IsNullOrWhiteSpace(result.Code)) throw new AccountGatewayUnavailableException();
                    return new AuthorizationCallback(result.Code, state, verifier, redirectUri);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { throw new AccountGatewayUnavailableException(); }
        }
        finally { listener.Stop(); }
    }

    private static async Task<CallbackResult?> ReadCallbackAsync(TcpClient client, int port, CancellationToken cancellationToken)
    {
        var stream = client.GetStream();
        var requestLine = await ReadBoundedLineAsync(stream, MaximumCallbackLineBytes, cancellationToken).ConfigureAwait(false);
        if (requestLine is null) return null;
        var parts = requestLine.Split(' ', 3);
        var bytesRead = requestLine.Length + 2;
        string? host = null;
        while (true)
        {
            var remainingBytes = MaximumCallbackHeaderBytes - bytesRead;
            if (remainingBytes <= 0) return null;
            var line = await ReadBoundedLineAsync(stream, Math.Min(MaximumCallbackLineBytes, remainingBytes), cancellationToken).ConfigureAwait(false);
            if (line is null) return null;
            bytesRead += line.Length + 2;
            if (bytesRead > MaximumCallbackHeaderBytes) return null;
            if (line.Length == 0) break;
            var separator = line.IndexOf(':');
            if (separator > 0 && line[..separator].Equals("Host", StringComparison.OrdinalIgnoreCase)) host = line[(separator + 1)..].Trim();
        }
        if (parts.Length != 3 || parts[0] != "GET" || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal)
            || host != $"127.0.0.1:{port}" || !parts[1].StartsWith(DesktopAccountProtocol.CallbackPath + "?", StringComparison.Ordinal))
            return null;
        var values = ParseQuery(parts[1][(DesktopAccountProtocol.CallbackPath.Length + 1)..]);
        if (values is null) return null;
        values.TryGetValue("code", out var code);
        values.TryGetValue("state", out var state);
        values.TryGetValue("error", out var error);
        return new CallbackResult(code, state, error);
    }

    private static async Task<string?> ReadBoundedLineAsync(Stream stream, int maximumBytes, CancellationToken cancellationToken)
    {
        using var line = new MemoryStream(Math.Min(maximumBytes, 1024));
        var buffer = new byte[1];
        while (true)
        {
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (bytesRead == 0)
            {
                if (line.Length == 0) return null;
                break;
            }
            if (buffer[0] == (byte)'\n') break;
            if (line.Length == maximumBytes) return null;
            line.WriteByte(buffer[0]);
        }
        var bytes = line.GetBuffer();
        var length = checked((int)line.Length);
        if (length > 0 && bytes[length - 1] == (byte)'\r') length--;
        return Encoding.ASCII.GetString(bytes, 0, length);
    }

    private static Dictionary<string, string>? ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            if (separator <= 0) return null;
            var key = Decode(pair[..separator]);
            var value = Decode(pair[(separator + 1)..]);
            if (key is null || value is null || !result.TryAdd(key, value)) return null;
        }
        return result;
    }

    private static string? Decode(string value)
    {
        try { return Uri.UnescapeDataString(value.Replace('+', ' ')); }
        catch (UriFormatException) { return null; }
    }

    private static async Task RespondAsync(TcpClient client, int status, LoopbackOutcome outcome, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(LoopbackPage.Html(outcome, CultureInfo.CurrentUICulture));
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Bad Request")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nContent-Security-Policy: {LoopbackPage.ContentSecurityPolicy}\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
        await client.GetStream().WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await client.GetStream().WriteAsync(body, cancellationToken).ConfigureAwait(false);
        CryptographicOperations.ZeroMemory(body);
        CryptographicOperations.ZeroMemory(header);
    }

    // ADR-0062 (adenda): só uma recusa explícita do servidor invalida a ligação, e essa é o 401 (token inválido/revogado).
    // 400, 403, 429 e 5xx podem vir de WAF, captive portal, proxy ou rate limit (muitas vezes com HTML) e contam como
    // servidor indisponível: nada é apagado e o cofre não é bloqueado. Os 403 do próprio servidor (prova de e-mail,
    // onboarding, âmbito da foto) não significam revogação.
    private static Exception MapResponseError(HttpStatusCode status) => status == HttpStatusCode.Unauthorized
        ? new AccountCredentialRejectedException()
        : new AccountGatewayUnavailableException();

    private static void OpenBrowser(Uri authorizeUri)
    {
        using var process = Process.Start(new ProcessStartInfo(authorizeUri.AbsoluteUri) { UseShellExecute = true });
        if (process is null) throw new AccountGatewayUnavailableException();
    }

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public void Dispose() => _http.Dispose();

    private sealed record AuthorizationCallback(string Code, string State, string Verifier, string RedirectUri);
    private sealed record CallbackResult(string? Code, string? State, string? Error);
    private sealed record TokenRequest(
        [property: JsonPropertyName("grant_type")] string GrantType,
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("client_id")] string ClientId,
        [property: JsonPropertyName("redirect_uri")] string RedirectUri,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("code_verifier")] string CodeVerifier,
        [property: JsonPropertyName("device_id")] Guid DeviceId,
        [property: JsonPropertyName("scope")] string Scope);
    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("token_type")] string? TokenType,
        [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt,
        [property: JsonPropertyName("scope")] string? Scope,
        [property: JsonPropertyName("device_id")] Guid DeviceId);
    private sealed record ProfileResponse(
        [property: JsonPropertyName("accountId")] Guid AccountId,
        [property: JsonPropertyName("email")] string? Email,
        [property: JsonPropertyName("emailVerified")] bool EmailVerified,
        [property: JsonPropertyName("displayName")] string? DisplayName,
        [property: JsonPropertyName("deviceName")] string? DeviceName,
        [property: JsonPropertyName("createdUtc")] DateTimeOffset CreatedUtc,
        [property: JsonPropertyName("expiresUtc")] DateTimeOffset ExpiresUtc,
        [property: JsonPropertyName("deviceId")] Guid DeviceId,
        [property: JsonPropertyName("linked")] bool? Linked,
        [property: JsonPropertyName("canWriteProfilePhoto")] bool CanWriteProfilePhoto,
        [property: JsonPropertyName("canShare")] bool CanShare = false);
}
