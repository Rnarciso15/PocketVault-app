// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class DesktopAccountGatewayTests
{
    // Relativo ao relógio: uma data fixa deixa de ser «futuro» e o teste começa a falhar com o passar do tempo.
    private static readonly DateTimeOffset Future = DateTimeOffset.UtcNow.AddDays(30);

    [Fact]
    public async Task A_bearer_from_another_origin_never_reaches_the_transport()
    {
        var handler = new RecordingHandler((_, _) => throw new InvalidOperationException("Unexpected network request."));
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { }, TimeSpan.FromSeconds(2));
        var credential = new DesktopAccountCredential(Guid.NewGuid(), new string('A', 43), Future,
            new Uri("https://alternate.example.test/"));

        await Assert.ThrowsAsync<AccountGatewayUnavailableException>(() => gateway.GetProfileAsync(credential, default));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void DefaultHttpHandlerDoesNotFollowRedirects()
    {
        using var handler = DesktopAccountGateway.CreateDefaultHttpMessageHandler();

        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public async Task DesktopAccountGateway_SendsPkceAndDevice()
    {
        var deviceId = Guid.NewGuid();
        var handler = new RecordingHandler((_, _) => Task.FromResult(TokenResponse(deviceId)));
        Uri? authorizationUri = null;
        Task<HttpStatusCode>? callbackTask = null;
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler,
            uri =>
            {
                authorizationUri = uri;
                callbackTask = Task.Run(() =>
                {
                    using var response = SendCallback(uri, "synthetic-code", GetQuery(uri)["state"]);
                    return response.StatusCode;
                });
            }, TimeSpan.FromSeconds(2));

        var credential = await gateway.LinkAsync(deviceId, "Synthetic device", CancellationToken.None);

        Assert.NotNull(authorizationUri);
        Assert.Equal(HttpStatusCode.OK, await callbackTask!);
        Assert.Equal(deviceId, credential.DeviceId);
        Assert.Equal(authorizationUri!.GetLeftPart(UriPartial.Authority) + "/", credential.IssuerOrigin!.AbsoluteUri);
        var authorize = GetQuery(authorizationUri!);
        var posted = handler.Requests.Single();
        using var payload = JsonDocument.Parse(posted.Body);
        var tokenRequest = payload.RootElement;
        var verifier = tokenRequest.GetProperty("code_verifier").GetString()!;
        var challenge = Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        Assert.Equal(challenge, authorize["code_challenge"]);
        Assert.Equal("S256", authorize["code_challenge_method"]);
        Assert.Equal(deviceId.ToString("D"), authorize["device_id"]);
        Assert.Equal(deviceId, tokenRequest.GetProperty("device_id").GetGuid());
        Assert.Equal(authorize["state"], tokenRequest.GetProperty("state").GetString());
        Assert.Equal("synthetic-code", tokenRequest.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Photo_write_link_requests_and_exchanges_the_explicit_optional_scope()
    {
        var deviceId = Guid.NewGuid();
        var scope = PocketVault.Core.Accounts.DesktopAccountProtocol.ProfilePhotoWriteScope;
        var handler = new RecordingHandler((_, _) => Task.FromResult(TokenResponse(deviceId, scope)));
        Uri? authorizationUri = null;
        Task<HttpStatusCode>? callbackTask = null;
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, uri =>
        {
            authorizationUri = uri;
            callbackTask = Task.Run(() =>
            {
                using var response = SendCallback(uri, "synthetic-code", GetQuery(uri)["state"]);
                return response.StatusCode;
            });
        }, TimeSpan.FromSeconds(2));

        var credential = await gateway.LinkWithProfilePhotoWriteAsync(deviceId, "Synthetic device", CancellationToken.None);

        Assert.Equal(deviceId, credential.DeviceId);
        Assert.Equal(HttpStatusCode.OK, await callbackTask!);
        Assert.Equal(scope, GetQuery(authorizationUri!)["scope"]);
        using var token = JsonDocument.Parse(handler.Requests.Single().Body);
        Assert.Equal(scope, token.RootElement.GetProperty("scope").GetString());
    }

    [Fact]
    public async Task Profile_photo_gateway_reads_replaces_and_removes_with_the_account_bearer()
    {
        var photo = new byte[] { 0xff, 0xd8, 0x12, 0x34, 0xff, 0xd9 };
        var handler = new RecordingHandler((request, _) =>
        {
            if (request.Method != HttpMethod.Get)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(photo) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            return Task.FromResult(response);
        });
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { }, TimeSpan.FromSeconds(1));
        var credential = new DesktopAccountCredential(Guid.NewGuid(), new string('A', 43), Future);

        var downloaded = await gateway.GetProfilePhotoAsync(credential, CancellationToken.None);
        await gateway.ReplaceProfilePhotoAsync(credential, photo, CancellationToken.None);
        await gateway.RemoveProfilePhotoAsync(credential, CancellationToken.None);

        Assert.Equal(photo, downloaded);
        Assert.Equal(new[] { HttpMethod.Get, HttpMethod.Put, HttpMethod.Delete }, handler.Requests.Select(item => item.Method));
        Assert.All(handler.Requests, request => Assert.Equal("Bearer " + credential.AccessToken, request.Authorization));
        Assert.All(handler.Requests, request => Assert.Equal("/api/account/desktop/profile/photo", request.Uri!.AbsolutePath));
        Assert.Equal(photo, handler.Requests[1].Content);
    }

    [Fact]
    public async Task Family_member_avatar_is_a_bearer_get_bounded_to_16_KiB_and_checked_as_a_jpeg()
    {
        var membership = Guid.NewGuid();
        var avatar = new byte[] { 0xff, 0xd8, 0x01, 0x02, 0xff, 0xd9 };
        byte[] body = avatar; string type = "image/jpeg"; var status = HttpStatusCode.OK;
        var handler = new RecordingHandler((_, _) =>
        {
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return Task.FromResult(response);
        });
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { }, TimeSpan.FromSeconds(1));
        var credential = new DesktopAccountCredential(Guid.NewGuid(), new string('A', 43), Future);

        Assert.Equal(avatar, await gateway.GetFamilyMemberAvatarAsync(credential, membership, CancellationToken.None));
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal($"/api/family/members/{membership}/avatar", request.Uri!.AbsolutePath);
        Assert.Equal("Bearer " + credential.AccessToken, request.Authorization);

        status = HttpStatusCode.NotFound;
        Assert.Null(await gateway.GetFamilyMemberAvatarAsync(credential, membership, CancellationToken.None));

        status = HttpStatusCode.OK;
        foreach (var (bytes, mediaType) in new (byte[], string)[]
        {
            (new byte[16_385].Select((_, i) => i == 0 ? (byte)0xff : (byte)1).ToArray(), "image/jpeg"),   // maior que 16 KiB
            (avatar, "image/png"),                                                                              // tipo errado
            (new byte[] { 0x89, 0x50, 0x4e, 0x47, 1, 2 }, "image/jpeg"),                                         // não é JPEG
            (new byte[] { 0xff, 0xd8 }, "image/jpeg"),                                                           // truncado
        })
        {
            (body, type) = (bytes, mediaType);
            await Assert.ThrowsAsync<AccountGatewayUnavailableException>(() => gateway.GetFamilyMemberAvatarAsync(credential, membership, CancellationToken.None));
        }
        await Assert.ThrowsAsync<ArgumentException>(() => gateway.GetFamilyMemberAvatarAsync(credential, Guid.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task Profile_response_exceeding_the_small_json_contract_is_rejected()
    {
        var deviceId = Guid.NewGuid();
        using var json = JsonContent.Create(new
        {
            accountId = Guid.NewGuid(),
            email = "synthetic@example.invalid",
            emailVerified = true,
            displayName = "Synthetic",
            deviceName = "Synthetic device",
            createdUtc = Future.AddDays(-1),
            expiresUtc = Future,
            deviceId,
            linked = true,
            canWriteProfilePhoto = false,
            padding = new string('x', 16 * 1024)
        });
        var body = await json.ReadAsByteArrayAsync();
        var content = new StreamContent(new NonSeekableMemoryStream(body));
        Assert.Null(content.Headers.ContentLength);
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        }));
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { }, TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<AccountGatewayUnavailableException>(() => gateway.GetProfileAsync(
            new DesktopAccountCredential(deviceId, new string('A', 43), Future), CancellationToken.None));
    }

    [Fact]
    public async Task RejectsInvalidOrRepeatedCallback()
    {
        var deviceId = Guid.NewGuid();
        var handler = new RecordingHandler((_, _) => Task.FromResult(TokenResponse(deviceId)));
        Task<HttpStatusCode[]>? callbackTask = null;
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler,
            uri =>
            {
                callbackTask = Task.Run(() =>
                {
                    using var first = SendCallback(uri, "synthetic-code", "wrong-state");
                    using var second = SendCallback(uri, "synthetic-code", "wrong-state");
                    return new[] { first.StatusCode, second.StatusCode };
                });
            }, TimeSpan.FromSeconds(2));

        var error = await Assert.ThrowsAsync<AccountGatewayUnavailableException>(
            () => gateway.LinkAsync(deviceId, "Synthetic device", CancellationToken.None));

        Assert.Equal(new[] { HttpStatusCode.BadRequest, HttpStatusCode.BadRequest }, await callbackTask!);
        Assert.Empty(handler.Requests);
        Assert.DoesNotContain("synthetic-code", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SlowLocalClientDoesNotBlockValidCallback()
    {
        var deviceId = Guid.NewGuid();
        var handler = new RecordingHandler((_, _) => Task.FromResult(TokenResponse(deviceId)));
        Task<HttpStatusCode>? callbackTask = null;
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler,
            uri =>
            {
                callbackTask = Task.Run(async () =>
                {
                    using var stalled = await OpenIncompleteCallback(uri);
                    await Task.Delay(TimeSpan.FromMilliseconds(2300));
                    using var response = SendCallback(uri, "synthetic-code", GetQuery(uri)["state"]);
                    return response.StatusCode;
                });
            }, TimeSpan.FromSeconds(5));

        var credential = await gateway.LinkAsync(deviceId, "Synthetic device", CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, await callbackTask!);
        Assert.Equal(deviceId, credential.DeviceId);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task OversizedRequestLineDoesNotBlockValidCallback()
    {
        var deviceId = Guid.NewGuid();
        var handler = new RecordingHandler((_, _) => Task.FromResult(TokenResponse(deviceId)));
        Task<HttpStatusCode>? callbackTask = null;
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler,
            uri =>
            {
                callbackTask = Task.Run(async () =>
                {
                    using var oversized = await OpenOversizedCallback(uri);
                    await Task.Delay(TimeSpan.FromMilliseconds(250));
                    using var response = SendCallback(uri, "synthetic-code", GetQuery(uri)["state"]);
                    return response.StatusCode;
                });
            }, TimeSpan.FromSeconds(5));

        var credential = await gateway.LinkAsync(deviceId, "Synthetic device", CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, await callbackTask!);
        Assert.Equal(deviceId, credential.DeviceId);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Cancellation_DoesNotExchangeAuthorizationCode()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new RecordingHandler((_, _) => Task.FromResult(TokenResponse(Guid.NewGuid())));
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => cancellation.Cancel(),
            TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => gateway.LinkAsync(Guid.NewGuid(), "Synthetic device", cancellation.Token));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ShortTimeout_DoesNotExchangeAuthorizationCode()
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(TokenResponse(Guid.NewGuid())));
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { },
            TimeSpan.FromMilliseconds(40));

        await Assert.ThrowsAsync<AccountGatewayUnavailableException>(
            () => gateway.LinkAsync(Guid.NewGuid(), "Synthetic device", CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RejectsProfileForDifferentDevice()
    {
        var token = new string('A', 43);
        var expectedDevice = Guid.NewGuid();
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new ProfileResponse(Guid.NewGuid(), "synthetic@example.invalid", true,
                "Synthetic", "Synthetic device", Future.AddDays(-1), Future, Guid.NewGuid(), true))
        }));
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { }, TimeSpan.FromSeconds(1));

        var error = await Assert.ThrowsAsync<AccountGatewayUnavailableException>(() => gateway.GetProfileAsync(
            new DesktopAccountCredential(expectedDevice, token, Future), CancellationToken.None));

        Assert.DoesNotContain(token, error.Message, StringComparison.Ordinal);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Only_401_on_the_profile_is_an_explicit_credential_rejection()
    {
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { }, TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<AccountCredentialRejectedException>(() => gateway.GetProfileAsync(
            new DesktopAccountCredential(Guid.NewGuid(), new string('A', 43), Future), CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Intermediary_style_refusals_are_unavailability_not_credential_rejection(HttpStatusCode status)
    {
        // Um WAF, captive portal, proxy ou rate limit pode devolver 400/403/429 com HTML: nunca é recusa explícita do servidor.
        var handler = new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent("<html><body>Blocked by synthetic gateway</body></html>", Encoding.UTF8, "text/html")
        }));
        using var gateway = new DesktopAccountGateway(EndpointStore.Https, handler, _ => { }, TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<AccountGatewayUnavailableException>(() => gateway.GetProfileAsync(
            new DesktopAccountCredential(Guid.NewGuid(), new string('A', 43), Future), CancellationToken.None));
    }

    private static HttpResponseMessage TokenResponse(Guid deviceId, string scope = "account.profile account.device") => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            access_token = new string('A', 43),
            token_type = "Bearer",
            expires_at = Future,
            scope,
            device_id = deviceId
        })
    };

    private static HttpResponseMessage SendCallback(Uri authorizationUri, string code, string state)
    {
        var authorization = GetQuery(authorizationUri);
        var callback = new Uri(authorization["redirect_uri"] + "?code=" + Uri.EscapeDataString(code)
            + "&state=" + Uri.EscapeDataString(state));
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        return client.GetAsync(callback).GetAwaiter().GetResult();
    }

    private static async Task<TcpClient> OpenIncompleteCallback(Uri authorizationUri)
    {
        var callback = new Uri(GetQuery(authorizationUri)["redirect_uri"]);
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(callback.Host, callback.Port);
            var request = Encoding.ASCII.GetBytes("GET " + callback.AbsolutePath + "?code=partial");
            await client.GetStream().WriteAsync(request);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<TcpClient> OpenOversizedCallback(Uri authorizationUri)
    {
        var callback = new Uri(GetQuery(authorizationUri)["redirect_uri"]);
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(callback.Host, callback.Port);
            var request = Encoding.ASCII.GetBytes("GET /" + new string('A', 64 * 1024));
            await client.GetStream().WriteAsync(request);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static Dictionary<string, string> GetQuery(Uri uri) => uri.Query.TrimStart('?')
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(part => part.Split('=', 2))
        .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1]), StringComparer.Ordinal);

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class EndpointStore(DesktopServerEndpoint? endpoint) : IDesktopServerEndpointStore
    {
        public static EndpointStore Https => new(new DesktopServerEndpoint(new Uri("https://cloud.example.test/")));
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(endpoint);
        public Task SaveAsync(DesktopServerEndpoint value, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed record CapturedRequest(HttpMethod Method, Uri? Uri, string Body, byte[] Content, string? Authorization);

    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Requests.Add(new CapturedRequest(request.Method, request.RequestUri, Encoding.UTF8.GetString(content), content,
                request.Headers.Authorization?.ToString()));
            return await responder(request, cancellationToken);
        }
    }

    private sealed class NonSeekableMemoryStream(byte[] buffer) : MemoryStream(buffer)
    {
        public override bool CanSeek => false;
    }

    private sealed record ProfileResponse(
        [property: JsonPropertyName("accountId")] Guid AccountId,
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("emailVerified")] bool EmailVerified,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("deviceName")] string DeviceName,
        [property: JsonPropertyName("createdUtc")] DateTimeOffset CreatedUtc,
        [property: JsonPropertyName("expiresUtc")] DateTimeOffset ExpiresUtc,
        [property: JsonPropertyName("deviceId")] Guid DeviceId,
        [property: JsonPropertyName("linked")] bool Linked);
}
