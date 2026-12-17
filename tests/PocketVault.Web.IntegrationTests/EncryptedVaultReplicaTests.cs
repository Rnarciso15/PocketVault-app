// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Infrastructure.Replica;

namespace PocketVault.Web.IntegrationTests;

public sealed class EncryptedVaultReplicaTests
{
    [Fact]
    public async Task Reader_Accepts_Only_A_Valid_Encrypted_Snapshot()
    {
        await using var replica = await SyntheticReplica.CreateAsync();

        var snapshot = await new FileEncryptedVaultSnapshotReader(replica.Path)
            .ReadConfiguredSnapshotAsync();

        Assert.Equal((byte)2, snapshot.Header.FormatVersion);
        Assert.Equal(1u, snapshot.Header.SchemaVersion);
        Assert.Equal(256 * 1024, snapshot.Header.KdfMemoryKiB);
        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(16, entry.EntryId.ToByteArray().Length);
        Assert.NotEmpty(entry.Envelope);
    }

    [Fact]
    public async Task Reader_Rejects_A_Snapshot_Whose_Header_Belongs_To_Another_Vault()
    {
        await using var replica = await SyntheticReplica.CreateAsync();
        var snapshot = await new FileEncryptedVaultSnapshotReader(replica.Path).ReadConfiguredSnapshotAsync();

        await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(() =>
            new FileEncryptedVaultSnapshotReader(replica.Path).ReadSnapshotAsync(Guid.NewGuid()));
        var selected = await new FileEncryptedVaultSnapshotReader(replica.Path).ReadSnapshotAsync(snapshot.Header.VaultId);
        Assert.Equal(snapshot.Header.VaultId, selected.Header.VaultId);
    }

    [Theory]
    [InlineData(ReplicaMutation.EmptyFile)]
    [InlineData(ReplicaMutation.InvalidJson)]
    [InlineData(ReplicaMutation.UnsupportedVersion)]
    [InlineData(ReplicaMutation.InvalidIdentifier)]
    [InlineData(ReplicaMutation.InvalidSalt)]
    [InlineData(ReplicaMutation.EmptyWrappedVaultKey)]
    [InlineData(ReplicaMutation.EmptyEnvelope)]
    [InlineData(ReplicaMutation.TooManyEntries)]
    public async Task Reader_Fails_Closed_For_Invalid_Replica(ReplicaMutation mutation)
    {
        await using var replica = await SyntheticReplica.CreateAsync(mutation);
        var reader = new FileEncryptedVaultSnapshotReader(replica.Path);

        await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(
            () => reader.ReadConfiguredSnapshotAsync());
    }

    [Fact]
    public async Task Reader_Fails_Closed_For_Missing_Or_Oversized_Replica()
    {
        var directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"PocketVault-Web-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);

        try
        {
            var missing = new FileEncryptedVaultSnapshotReader(
                System.IO.Path.Combine(directory, "missing.json"));
            await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(
                () => missing.ReadConfiguredSnapshotAsync());

            var oversizedPath = System.IO.Path.Combine(directory, "oversized.json");
            await using (var stream = new FileStream(
                oversizedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.SetLength(FileEncryptedVaultSnapshotReader.MaximumReplicaBytes + 1L);
            }

            var oversized = new FileEncryptedVaultSnapshotReader(oversizedPath);
            await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(
                () => oversized.ReadConfiguredSnapshotAsync());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Api_Returns_Only_Encrypted_Fields_Without_Cache_Or_Physical_Path()
    {
        await using var replica = await SyntheticReplica.CreateAsync();
        var snapshot = await new FileEncryptedVaultSnapshotReader(replica.Path).ReadConfiguredSnapshotAsync();
        await using var factory = CreateAuthorizedFactory(replica.Path, snapshot.Header.VaultId);
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.GetAsync($"/api/vaults/{snapshot.Header.VaultId:D}/replica");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(replica.Directory, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic plaintext", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("revision", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("masterKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"vek\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Api_Uses_Pvlt_BigEndian_Identifiers_For_Browser_Envelope_Binding()
    {
        await using var replica = await SyntheticReplica.CreateAsync();
        var snapshot = await new FileEncryptedVaultSnapshotReader(replica.Path).ReadConfiguredSnapshotAsync();
        await using var factory = CreateAuthorizedFactory(replica.Path, snapshot.Header.VaultId);
        using var client = CreateAuthenticatedClient(factory);

        using var document = JsonDocument.Parse(await client.GetStringAsync($"/api/vaults/{snapshot.Header.VaultId:D}/replica"));

        Assert.Equal(
            Base64UrlBigEndian(snapshot.Header.VaultId),
            document.RootElement.GetProperty("header").GetProperty("vaultId").GetString());
        Assert.Equal(
            Base64UrlBigEndian(snapshot.Header.VaultKeyId),
            document.RootElement.GetProperty("header").GetProperty("vaultKeyId").GetString());
        Assert.Equal(
            Base64UrlBigEndian(snapshot.Entries[0].EntryId),
            document.RootElement.GetProperty("entries")[0].GetProperty("entryId").GetString());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Api_Has_No_Write_Methods(string method)
    {
        await using var replica = await SyntheticReplica.CreateAsync();
        await using var factory = CreateFactory(replica.Path);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/vaults/00000000-0000-0000-0000-000000000001/replica");
        using var response = await client.SendAsync(request);

        Assert.False(response.IsSuccessStatusCode);
        Assert.True(
            new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.NotFound }
                .Contains(response.StatusCode));
    }

    [Fact]
    public async Task Api_With_Missing_Configuration_Fails_Closed_Without_Path()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/vaults/00000000-0000-0000-0000-000000000001/replica");
        var responseText = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.DoesNotContain(AppContext.BaseDirectory, responseText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Replica_Path_Requires_Explicit_Relative_Path_Under_Portable_Base()
    {
        Assert.False(EncryptedVaultReplicaPath.TryResolve(null, out _));
        Assert.False(EncryptedVaultReplicaPath.TryResolve("..\\vault.db", out _));
        Assert.False(EncryptedVaultReplicaPath.TryResolve(System.IO.Path.GetTempPath(), out _));

        Assert.True(EncryptedVaultReplicaPath.TryResolve("replica\\vault.json", out var resolved));
        Assert.StartsWith(AppContext.BaseDirectory, resolved, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The dedicated login page shows the account form immediately. The unlock form remains hidden
    /// until the server confirms a session and the browser reaches /vault.
    /// </summary>
    [Fact]
    public async Task Login_Page_Shows_Sign_In_Without_A_Session_Check_Placeholder()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient();
        var page = await client.GetStringAsync("/login");

        // Whole opening tags, because Blazor's CSS isolation adds its own attribute to each element
        // and the order of attributes is not something to depend on.
        static string Tag(string page, string element, string marker)
        {
            var match = System.Text.RegularExpressions.Regex.Match(page, $"<{element}\\b[^>]*\\b{marker}\\b[^>]*>");
            Assert.True(match.Success, $"no <{element}> carrying {marker}");
            return match.Value;
        }
        static bool Has(string tag, string attribute) =>
            System.Text.RegularExpressions.Regex.IsMatch(tag, $"\\s{attribute}(?=[\\s>=])");

        Assert.DoesNotContain("data-vault-checking", page);
        Assert.False(Has(Tag(page, "section", "data-vault-signin"), "hidden"));
        Assert.True(Has(Tag(page, "section", "data-vault-locked"), "hidden"), "the unlock form waits for the session");
        Assert.Contains("id=\"vault-master-password\"", page);
        Assert.True(Has(Tag(page, "button", "data-vault-unlock"), "disabled"));
    }

    /// <summary>A raiz apresenta a landing pública e mantém a rota do cofre.</summary>
    [Fact]
    public async Task The_Root_Serves_The_Public_Landing()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync("/");
        var page = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<html lang=\"pt-PT\"", page, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Web_References_Core_But_Not_Desktop_Infrastructure_Or_Unlocked_Session_Types()
    {
        var webAssembly = typeof(Program).Assembly;
        Assert.Contains(webAssembly.GetReferencedAssemblies(), assembly => assembly.Name == "PocketVault.Core");
        Assert.DoesNotContain(webAssembly.GetReferencedAssemblies(), assembly => assembly.Name == "PocketVault.Infrastructure");

        var readerMethods = typeof(IEncryptedVaultSnapshotReader).GetMethods();
        Assert.Single(readerMethods);
        Assert.Equal("ReadSnapshotAsync", readerMethods[0].Name);

        var publicSurface = typeof(EncryptedVaultReplicaSnapshot)
            .GetProperties()
            .Select(property => property.Name);
        Assert.DoesNotContain(publicSurface, name => name.Contains("Password", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(publicSurface, name => name.Contains("MasterKey", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(publicSurface, name => name.Contains("VaultAccess", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(publicSurface, name => name.Contains("Plaintext", StringComparison.OrdinalIgnoreCase));
    }

    private static WebApplicationFactory<Program> CreateFactory(string replicaPath, Guid? configuredVaultId = null, IAuthStore? authStore = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            var vaultId = new FileEncryptedVaultSnapshotReader(replicaPath).ReadConfiguredSnapshotAsync().GetAwaiter().GetResult().Header.VaultId;
            builder.UseSetting("PocketVault:WebAuthn:InitialVaultId", vaultId.ToString("D"));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new SyntheticCloudEntitlementSource());
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton<IEncryptedVaultSnapshotReader>(
                    new FileEncryptedVaultSnapshotReader(replicaPath));
                if (authStore is not null)
                {
                    services.RemoveAll<IAuthStore>();
                    services.AddSingleton<IAuthStore>(authStore);
                }
            });
        });

    private static WebApplicationFactory<Program> CreateAuthorizedFactory(string path, Guid vaultId)
    {
        var accountId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        return CreateFactory(path, vaultId, new SyntheticAuthStore(accountId, vaultId));
    }

    private static HttpClient CreateAuthenticatedClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", "__Host-PocketVault-Session=synthetic-owner");
        return client;
    }

    private sealed class SyntheticAuthStore(Guid accountId, Guid vaultId) : IAuthStore
    {
        public Task<bool> IsActiveAccountAsync(Guid requestedAccountId, CancellationToken cancellationToken) => Task.FromResult(requestedAccountId == accountId);
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid requestedAccountId, CancellationToken cancellationToken) => Task.FromResult<(string Token, AuthSession Session)?>(null);
        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken) => Task.FromResult<AuthSession?>(token == "synthetic-owner" ? new(accountId, DateTimeOffset.UtcNow.AddHours(1)) : null);
        public Task RevokeSessionAsync(string token, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> RevokeOtherSessionsAsync(Guid requestedAccountId, string currentToken, CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<bool> HasOwnerAccessAsync(Guid requestedAccountId, Guid requestedVaultId, CancellationToken cancellationToken) => Task.FromResult(requestedAccountId == accountId && requestedVaultId == vaultId);
    }

    private static string Base64UrlBigEndian(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public enum ReplicaMutation
    {
        EmptyFile,
        InvalidJson,
        UnsupportedVersion,
        InvalidIdentifier,
        InvalidSalt,
        EmptyWrappedVaultKey,
        EmptyEnvelope,
        TooManyEntries
    }

    private sealed class SyntheticReplica : IAsyncDisposable
    {
        private SyntheticReplica(string directory, string path)
        {
            Directory = directory;
            Path = path;
        }

        public string Directory { get; }
        public string Path { get; }

        public static async Task<SyntheticReplica> CreateAsync(ReplicaMutation? mutation = null)
        {
            var directory = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"PocketVault-Web-{Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(directory);
            var path = System.IO.Path.Combine(directory, "encrypted-replica.json");

            if (mutation == ReplicaMutation.EmptyFile)
            {
                await File.WriteAllTextAsync(path, string.Empty);
                return new SyntheticReplica(directory, path);
            }

            if (mutation == ReplicaMutation.InvalidJson)
            {
                await File.WriteAllTextAsync(path, "{");
                return new SyntheticReplica(directory, path);
            }

            var header = new Dictionary<string, object?>
            {
                ["formatVersion"] = 2,
                ["schemaVersion"] = 1,
                ["vaultId"] = Base64Url(1),
                ["kdfAlgorithm"] = 1,
                ["kdfMemoryKiB"] = 256 * 1024,
                ["kdfIterations"] = 3,
                ["kdfParallelism"] = 4,
                ["salt"] = Base64Url(17),
                ["vaultKeyId"] = Base64Url(33),
                ["wrappedVaultKey"] = Base64Url(49, 4)
            };
            var entries = new List<Dictionary<string, object?>>
            {
                new()
                {
                    ["entryId"] = Base64Url(65),
                    ["envelope"] = Base64Url(81, 4)
                }
            };

            switch (mutation)
            {
                case ReplicaMutation.UnsupportedVersion:
                    header["formatVersion"] = 3;
                    break;
                case ReplicaMutation.InvalidIdentifier:
                    header["vaultId"] = Convert.ToBase64String(new byte[16])
                        .TrimEnd('=')
                        .Replace('+', '-')
                        .Replace('/', '_');
                    break;
                case ReplicaMutation.InvalidSalt:
                    header["salt"] = Base64Url(17, 15);
                    break;
                case ReplicaMutation.EmptyWrappedVaultKey:
                    header["wrappedVaultKey"] = string.Empty;
                    break;
                case ReplicaMutation.EmptyEnvelope:
                    entries[0]["envelope"] = string.Empty;
                    break;
                case ReplicaMutation.TooManyEntries:
                    entries = Enumerable.Range(0, FileEncryptedVaultSnapshotReader.MaximumEntries + 1)
                        .Select(index => new Dictionary<string, object?>
                        {
                            ["entryId"] = Base64Url(index + 1),
                            ["envelope"] = Base64Url(81, 4)
                        })
                        .ToList();
                    break;
            }

            var snapshot = new Dictionary<string, object?>
            {
                ["version"] = 1,
                ["header"] = header,
                ["entries"] = entries
            };

            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(snapshot));
            return new SyntheticReplica(directory, path);
        }

        public ValueTask DisposeAsync()
        {
            System.IO.Directory.Delete(Directory, recursive: true);
            return ValueTask.CompletedTask;
        }

        private static string Base64Url(int firstByte, int length = 16)
        {
            var bytes = Enumerable.Range(0, length)
                .Select(index => unchecked((byte)(firstByte + index)))
                .ToArray();
            return Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
    }
}
