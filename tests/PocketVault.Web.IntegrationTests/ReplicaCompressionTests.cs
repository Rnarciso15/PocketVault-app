// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Infrastructure.Replica;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.WebDevelopmentReplica;

namespace PocketVault.Web.IntegrationTests;

/// <summary>A réplica vai comprimida a quem o pede, e só ela: a compressão por HTTPS não se liga ao site inteiro.</summary>
public sealed class ReplicaCompressionTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PocketVault-ReplicaCompression-{Guid.NewGuid():N}");
    private readonly SqlServerDisposableFixture _fixture = new();
    private string _path = string.Empty;
    private CustomerAccountPair _accounts = null!;
    private string _session = string.Empty;
    private EncryptedVaultReplicaSnapshot _snapshot = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "vault.json");
        await File.WriteAllBytesAsync(_path, await DevelopmentReplicaGenerator.GenerateJsonAsync());
        _snapshot = await new FileEncryptedVaultSnapshotReader(_path).ReadConfiguredSnapshotAsync();

        await _fixture.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _session = (await new SqlServerAuthStore(_fixture.ConnectionString)
            .CreateSessionAsync(_accounts.AccountA, CancellationToken.None))!.Value.Token;
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            var vaultId = new FileEncryptedVaultSnapshotReader(_path).ReadConfiguredSnapshotAsync().GetAwaiter().GetResult().Header.VaultId;
            builder.UseSetting("PocketVault:WebAuthn:InitialVaultId", vaultId.ToString("D"));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<IAuthStore>();
                services.AddSingleton<IAuthStore>(new SqlServerAuthStore(_fixture.ConnectionString));
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton<IEncryptedVaultSnapshotReader>(new SyntheticSnapshotReader(_snapshot));
            });
        });

    private async Task<HttpResponseMessage> GetAsync(HttpClient client, string acceptEncoding)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/vaults/{_accounts.VaultA:D}/replica");
        request.Headers.AcceptEncoding.ParseAdd(acceptEncoding);
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData("gzip", "gzip")]
    [InlineData("br", "br")]
    public async Task The_Replica_Is_Compressed_For_A_Client_That_Accepts_It_And_Decodes_To_The_Same_Bytes(string accept, string expected)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var plain = await GetAsync(client, "identity");
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        var expectedBytes = await plain.Content.ReadAsByteArrayAsync();
        using var compressed = await GetAsync(client, accept);
        var compressedBytes = await compressed.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, compressed.StatusCode);
        Assert.Equal(expected, string.Join(",", compressed.Content.Headers.ContentEncoding));
        Assert.Contains("Accept-Encoding", compressed.Headers.Vary);
        Assert.Equal("no-store", compressed.Headers.CacheControl?.ToString());
        Assert.True(compressedBytes.Length < expectedBytes.Length, "a resposta comprimida devia ser mais pequena");

        using var input = new MemoryStream(compressedBytes);
        await using Stream decoder = expected == "gzip"
            ? new GZipStream(input, CompressionMode.Decompress)
            : new BrotliStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        await decoder.CopyToAsync(output);
        Assert.Equal(expectedBytes, output.ToArray());
    }

    [Fact]
    public async Task A_Client_That_Does_Not_Ask_For_Compression_Gets_Plain_Bytes()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, "identity");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(response.Content.Headers.ContentEncoding);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Compression_Is_Not_Switched_On_For_Any_Other_Route()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/antiforgery");
        request.Headers.AcceptEncoding.ParseAdd("br, gzip");
        request.Headers.Add("Cookie", $"__Host-PocketVault-Session={_session}");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    private sealed class SyntheticSnapshotReader(EncryptedVaultReplicaSnapshot snapshot) : IEncryptedVaultSnapshotReader
    {
        public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(snapshot with { Header = snapshot.Header with { VaultId = vaultId } });
        }
    }
}
