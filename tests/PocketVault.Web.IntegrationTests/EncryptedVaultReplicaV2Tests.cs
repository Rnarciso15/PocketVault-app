// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Infrastructure.Replica;
using PocketVault.Core.Licensing;

namespace PocketVault.Web.IntegrationTests;

public sealed class EncryptedVaultReplicaV2Tests
{
    [Fact]
    public void Http_Projection_Fails_Closed_For_An_Unsupported_Snapshot_Version()
    {
        var snapshot = new EncryptedVaultReplicaSnapshot(99, null!, [], []);

        Assert.Throws<EncryptedVaultReplicaUnavailableException>(
            () => EncryptedReplicaDocument.ToSnapshotResponse(snapshot));
    }

    [Fact]
    public async Task Reader_Accepts_Strict_V1_And_V2_And_Only_V2_Carries_Notes()
    {
        await using var v1 = await Replica.CreateAsync(version: 1);
        await using var v2 = await Replica.CreateAsync(version: 2);

        var v1Snapshot = await new FileEncryptedVaultSnapshotReader(v1.Path).ReadConfiguredSnapshotAsync();
        var v2Snapshot = await new FileEncryptedVaultSnapshotReader(v2.Path).ReadConfiguredSnapshotAsync();

        Assert.Equal(1, v1Snapshot.Version);
        Assert.Empty(v1Snapshot.Notes);
        Assert.InRange(v2Snapshot.LastModifiedUtc!.Value, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(2, v2Snapshot.Version);
        Assert.Single(v2Snapshot.Notes);
    }

    [Theory]
    [InlineData("unknown-version")]
    [InlineData("missing-notes")]
    [InlineData("notes-in-v1")]
    [InlineData("extra-property")]
    [InlineData("duplicate-note-id")]
    [InlineData("noncanonical-note-id")]
    [InlineData("empty-note-envelope")]
    [InlineData("too-many-notes")]
    public async Task Reader_Fails_Closed_For_Invalid_V2_Shapes(string mutation)
    {
        await using var replica = await Replica.CreateAsync(version: 2, mutation);
        await Assert.ThrowsAsync<EncryptedVaultReplicaUnavailableException>(
            () => new FileEncryptedVaultSnapshotReader(replica.Path).ReadConfiguredSnapshotAsync());
    }

    [Fact]
    public async Task Atomic_Api_Returns_Only_One_Ciphertext_Snapshot_And_Legacy_Endpoints_Reject_V2()
    {
        await using var replica = await Replica.CreateAsync(version: 2);
        var snapshot = await new FileEncryptedVaultSnapshotReader(replica.Path).ReadConfiguredSnapshotAsync();
        await using var factory = CreateAuthorizedFactory(replica.Path, snapshot.Header.VaultId);
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.GetAsync($"/api/vaults/{snapshot.Header.VaultId:D}/replica");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        // How old the copy is travels as a header; the strictly validated body carries nothing else.
        Assert.NotNull(response.Content.Headers.LastModified);
        Assert.InRange(response.Content.Headers.LastModified!.Value, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("lastModified", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(replica.Directory, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("plaintext", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("revision", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("masterKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"vek\"", json, StringComparison.OrdinalIgnoreCase);

        using var document = JsonDocument.Parse(json);
        Assert.Equal(2, document.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("notes").GetArrayLength());
        var note = document.RootElement.GetProperty("notes")[0];
        Assert.Equal(2, note.EnumerateObject().Count());
        Assert.True(note.TryGetProperty("noteId", out _));
        Assert.True(note.TryGetProperty("envelope", out _));

        using var header = await client.GetAsync("/api/vault/header");
        using var entries = await client.GetAsync("/api/vault/entries");
        Assert.Equal(HttpStatusCode.NotFound, header.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, entries.StatusCode);

        using var write = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/vault/replica"));
        Assert.False(write.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Anonymous_ProductionReplicaRequestIsRejectedBeforeReadingTheSnapshot()
    {
        var reader = new CountingSnapshotReader();
        var webRoot = CreateStagingWebRoot();
        try
        {
            await using var factory = CreateFactory("unused-synthetic-replica.json", "Staging", reader, webRootPath: webRoot);
            using var client = factory.CreateClient();
            using var response = await client.GetAsync("/api/vault/replica");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(0, reader.ReadCount);
        }
        finally { Directory.Delete(webRoot, recursive: true); }
    }

    [Fact]
    public async Task AuthenticatedNonOwner_ProductionReplicaRequestIsRejectedBeforeReadingTheSnapshot()
    {
        var configuredVaultId = Guid.NewGuid();
        var unrelatedVaultId = Guid.NewGuid();
        var noMembershipAccountId = Guid.NewGuid();
        var otherVaultOwnerAccountId = Guid.NewGuid();
        var reader = new CountingSnapshotReader();
        var authStore = new SyntheticAuthStore(
            new Dictionary<string, Guid>
            {
                ["synthetic-no-membership-session"] = noMembershipAccountId,
                ["synthetic-other-vault-owner-session"] = otherVaultOwnerAccountId
            },
            new HashSet<(Guid AccountId, Guid VaultId)> { (otherVaultOwnerAccountId, unrelatedVaultId) });
        var webRoot = CreateStagingWebRoot();
        try
        {
            await using var factory = CreateFactory("unused-synthetic-replica.json", "Staging", reader,
                configuredVaultId, authStore, webRoot);
            using var client = factory.CreateClient();

            foreach (var token in new[] { "synthetic-no-membership-session", "synthetic-other-vault-owner-session" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/api/vault/replica");
                request.Headers.Add("Cookie", $"__Host-PocketVault-Session={token}");
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
                Assert.Equal(0, reader.ReadCount);
            }
        }
        finally { Directory.Delete(webRoot, recursive: true); }
    }

    [Fact]
    public async Task Api_Uses_BigEndian_Rfc_Identifier_Bytes_For_V2_Note_Context()
    {
        await using var replica = await Replica.CreateAsync(version: 2);
        var snapshot = await new FileEncryptedVaultSnapshotReader(replica.Path).ReadConfiguredSnapshotAsync();
        await using var factory = CreateAuthorizedFactory(replica.Path, snapshot.Header.VaultId);
        using var client = CreateAuthenticatedClient(factory);
        using var document = JsonDocument.Parse(await client.GetStringAsync("/api/vault/replica"));

        Assert.Equal(Base64UrlBigEndian(snapshot.Header.VaultId), document.RootElement.GetProperty("header").GetProperty("vaultId").GetString());
        Assert.Equal(Base64UrlBigEndian(snapshot.Header.VaultKeyId), document.RootElement.GetProperty("header").GetProperty("vaultKeyId").GetString());
        Assert.Equal(Base64UrlBigEndian(snapshot.Notes[0].NoteId), document.RootElement.GetProperty("notes")[0].GetProperty("noteId").GetString());
    }

    [Fact]
    public async Task Browser_Derived_Record_Route_Identity_Is_The_Canonical_Vault_Id()
    {
        await using var replica = await Replica.CreateAsync(version: 2);
        var snapshot = await new FileEncryptedVaultSnapshotReader(replica.Path).ReadConfiguredSnapshotAsync();
        await using var factory = CreateAuthorizedFactory(replica.Path, snapshot.Header.VaultId);
        using var client = CreateAuthenticatedClient(factory);
        using var document = JsonDocument.Parse(await client.GetStringAsync("/api/vault/replica"));

        // The browser builds the encrypted-record route by hex-formatting the big-endian
        // header bytes. Secure Notes CRUD addresses the canonical vault only if that text
        // is the same GUID the deployment configured as the first Owner's VaultId.
        Assert.Equal(snapshot.Header.VaultId.ToString("D"),
            RouteIdentity(document.RootElement.GetProperty("header").GetProperty("vaultId").GetString()!));
        Assert.Equal(snapshot.Notes[0].NoteId.ToString("D"),
            RouteIdentity(document.RootElement.GetProperty("notes")[0].GetProperty("noteId").GetString()!));
    }

    private static string RouteIdentity(string base64Url)
    {
        var padded = base64Url.Replace('-', '+').Replace('_', '/')
            .PadRight(base64Url.Length + ((4 - base64Url.Length % 4) % 4), '=');
        var hex = Convert.ToHexString(Convert.FromBase64String(padded)).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    // I3 (revisão .NET de 2026-11-18): acima do teto a réplica responde 413 `replica-too-large` e o cliente passa ao snapshot
    // paginado; precisa do cabeçalho cifrado (não secreto, o mesmo que a réplica devolve) porque não há rota de cabeçalho Web.
    [Fact]
    public async Task A_vault_over_the_replica_limit_answers_413_problem_json_with_the_encrypted_header_and_no_records()
    {
        var accountId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var vaultId = Guid.NewGuid();
        var header = SyntheticHeader(vaultId);
        await using var factory = CreateFactory("unused-synthetic-replica.json", snapshotReader: new TooLargeSnapshotReader(header),
            configuredVaultId: vaultId, authStore: new SyntheticAuthStore(
                new Dictionary<string, Guid> { ["synthetic-owner"] = accountId },
                new HashSet<(Guid AccountId, Guid VaultId)> { (accountId, vaultId) }));
        using var client = CreateAuthenticatedClient(factory);

        using var own = await client.GetAsync("/api/vault/replica");
        using var byId = await client.GetAsync($"/api/vaults/{vaultId:D}/replica");

        foreach (var response in new[] { own, byId })
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("replica-too-large", document.RootElement.GetProperty("error").GetString());
            var sent = document.RootElement.GetProperty("header");
            Assert.Equal(10, sent.EnumerateObject().Count());
            Assert.Equal(2, sent.GetProperty("formatVersion").GetInt32());
            Assert.Equal(header.KdfMemoryKiB, sent.GetProperty("kdfMemoryKiB").GetInt32());
            Assert.False(document.RootElement.TryGetProperty("entries", out _));
            Assert.False(document.RootElement.TryGetProperty("notes", out _));
        }
    }

    // I4: no máximo N leituras da réplica em simultâneo por processo (cada uma constrói o cofre inteiro em memória).
    [Fact]
    public async Task Replica_reads_over_the_concurrency_limit_get_503_with_retry_after_problem_json_and_recover_after_release()
    {
        var accountId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var vaultId = Guid.NewGuid();
        var reader = new BlockingSnapshotReader(SyntheticHeader(vaultId));
        await using var factory = CreateFactory("unused-synthetic-replica.json", snapshotReader: reader, configuredVaultId: vaultId,
            authStore: new SyntheticAuthStore(
                new Dictionary<string, Guid> { ["synthetic-owner"] = accountId },
                new HashSet<(Guid AccountId, Guid VaultId)> { (accountId, vaultId) }),
            maxConcurrentReplicaReads: 2);
        using var client = CreateAuthenticatedClient(factory);

        var first = client.GetAsync("/api/vault/replica");
        var second = client.GetAsync($"/api/vaults/{vaultId:D}/replica");
        await reader.WaitForEntriesAsync(2);

        using var third = await client.GetAsync("/api/vault/replica");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, third.StatusCode);
        Assert.Equal("2", Assert.Single(third.Headers.GetValues("Retry-After")));
        Assert.Equal("application/problem+json", third.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", Assert.Single(third.Headers.GetValues("Cache-Control")));
        using (var problem = JsonDocument.Parse(await third.Content.ReadAsStringAsync()))
            Assert.Equal("replica-busy", problem.RootElement.GetProperty("error").GetString());
        Assert.Equal(2, reader.Entered);

        reader.Release();
        using var firstDone = await first;
        using var secondDone = await second;
        Assert.Equal(HttpStatusCode.OK, firstDone.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondDone.StatusCode);
        using var after = await client.GetAsync("/api/vault/replica");
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task A_failed_replica_read_returns_its_slot_so_a_failing_store_never_exhausts_the_limit()
    {
        var accountId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var vaultId = Guid.NewGuid();
        var reader = new CountingSnapshotReader();
        await using var factory = CreateFactory("unused-synthetic-replica.json", snapshotReader: reader, configuredVaultId: vaultId,
            authStore: new SyntheticAuthStore(
                new Dictionary<string, Guid> { ["synthetic-owner"] = accountId },
                new HashSet<(Guid AccountId, Guid VaultId)> { (accountId, vaultId) }),
            maxConcurrentReplicaReads: 1);
        using var client = CreateAuthenticatedClient(factory);

        for (var i = 0; i < 4; i++)
        {
            using var response = await client.GetAsync("/api/vault/replica");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            // Falha do armazenamento (title fixo), nunca «ocupado»: a vaga foi devolvida de cada vez.
            Assert.False(problem.RootElement.TryGetProperty("error", out _));
        }
        Assert.Equal(4, reader.ReadCount);
    }

    private static EncryptedVaultHeader SyntheticHeader(Guid vaultId) => new(2, 1, vaultId, 1, 65536, 3, 2,
        new byte[16], Guid.NewGuid(), [21, 22, 23]);

    private sealed class TooLargeSnapshotReader(EncryptedVaultHeader header) : IEncryptedVaultSnapshotReader
    {
        public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default) =>
            throw new EncryptedVaultReplicaTooLargeException(header);
    }

    private sealed class BlockingSnapshotReader(EncryptedVaultHeader template) : IEncryptedVaultSnapshotReader
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim _entries = new(0);
        private int _entered;
        public int Entered => Volatile.Read(ref _entered);
        public void Release() => _release.TrySetResult();

        public async Task WaitForEntriesAsync(int count)
        {
            for (var i = 0; i < count; i++)
                Assert.True(await _entries.WaitAsync(TimeSpan.FromSeconds(30)), "O leitor sintético não foi chamado a tempo.");
        }

        public async Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _entered);
            _entries.Release();
            await _release.Task.WaitAsync(cancellationToken);
            var header = new EncryptedVaultHeader(template.FormatVersion, template.SchemaVersion, vaultId, template.KdfAlgorithm,
                template.KdfMemoryKiB, template.KdfIterations, template.KdfParallelism, template.Salt, template.VaultKeyId, template.WrappedVaultKey);
            return new EncryptedVaultReplicaSnapshot(2, header, [], []);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(string path, string environmentName = "Testing",
        IEncryptedVaultSnapshotReader? snapshotReader = null, Guid? configuredVaultId = null,
        IAuthStore? authStore = null, string? webRootPath = null, int? maxConcurrentReplicaReads = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder, environmentName);
            var selectedVaultId = configuredVaultId ?? (File.Exists(path)
                ? new FileEncryptedVaultSnapshotReader(path).ReadConfiguredSnapshotAsync().GetAwaiter().GetResult().Header.VaultId
                : Guid.Empty);
            if (selectedVaultId != Guid.Empty)
                builder.UseSetting("PocketVault:WebAuthn:InitialVaultId", selectedVaultId.ToString("D"));
            if (webRootPath is not null) builder.UseWebRoot(webRootPath);
            if (maxConcurrentReplicaReads is { } maxReads)
                builder.UseSetting("PocketVault:Replica:MaxConcurrentReads", maxReads.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (configuredVaultId is { } vaultId)
            {
                builder.UseSetting("PocketVault:WebAuthn:InitialVaultId", vaultId.ToString("D"));
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["PocketVault:WebAuthn:InitialVaultId"] = vaultId.ToString("D")
                    }));
            }
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICloudEntitlementSource>();
                services.AddSingleton<ICloudEntitlementSource>(new SyntheticCloudEntitlementSource());
                services.RemoveAll<IEncryptedVaultSnapshotReader>();
                services.AddSingleton(snapshotReader ?? new FileEncryptedVaultSnapshotReader(path));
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
        return CreateFactory(path, configuredVaultId: vaultId,
            authStore: new SyntheticAuthStore(
                new Dictionary<string, Guid> { ["synthetic-owner"] = accountId },
                new HashSet<(Guid AccountId, Guid VaultId)> { (accountId, vaultId) }));
    }

    private static HttpClient CreateAuthenticatedClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", "__Host-PocketVault-Session=synthetic-owner");
        return client;
    }

    private static string CreateStagingWebRoot()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "PocketVault-Staging-WebRoot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(webRoot, "marketing"));
        File.WriteAllText(Path.Combine(webRoot, "marketing", "index.html"), "<!doctype html><html lang=\"pt-PT\"></html>");
        return webRoot;
    }

    private sealed class CountingSnapshotReader : IEncryptedVaultSnapshotReader
    {
        public int ReadCount { get; private set; }

        public Task<EncryptedVaultReplicaSnapshot> ReadSnapshotAsync(Guid vaultId, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            throw new EncryptedVaultReplicaUnavailableException();
        }
    }

    private sealed class SyntheticAuthStore(
        IReadOnlyDictionary<string, Guid> sessions,
        IReadOnlySet<(Guid AccountId, Guid VaultId)> ownerMemberships) : IAuthStore
    {
        public Task<(string Token, AuthSession Session)?> CreateSessionAsync(Guid accountId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthSession?> ResolveSessionAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult(sessions.TryGetValue(token, out var accountId)
                ? new AuthSession(accountId, DateTimeOffset.UtcNow.AddMinutes(5))
                : null);

        public Task RevokeSessionAsync(string token, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<int> RevokeOtherSessionsAsync(Guid accountId, string currentToken, CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<bool> HasOwnerAccessAsync(Guid accountId, Guid vaultId, CancellationToken cancellationToken) =>
            Task.FromResult(ownerMemberships.Contains((accountId, vaultId)));
    }

    private static string Base64UrlBigEndian(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private sealed class Replica : IAsyncDisposable
    {
        private Replica(string directory, string path) { Directory = directory; Path = path; }
        public string Directory { get; }
        public string Path { get; }

        public static async Task<Replica> CreateAsync(int version, string? mutation = null)
        {
            var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"PocketVault-WebV2-{Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(directory);
            var path = System.IO.Path.Combine(directory, "replica.json");
            var header = new Dictionary<string, object?>
            {
                ["formatVersion"] = 2, ["schemaVersion"] = 1,
                ["vaultId"] = Identifier(1), ["kdfAlgorithm"] = 1,
                ["kdfMemoryKiB"] = 256 * 1024, ["kdfIterations"] = 3,
                ["kdfParallelism"] = 4, ["salt"] = Identifier(17),
                ["vaultKeyId"] = Identifier(33), ["wrappedVaultKey"] = Base64Url([1, 2, 3, 4])
            };
            var entries = new List<Dictionary<string, object?>> { new() { ["entryId"] = Identifier(49), ["envelope"] = Base64Url([5, 6, 7, 8]) } };
            var notes = new List<Dictionary<string, object?>> { new() { ["noteId"] = Identifier(65), ["envelope"] = Base64Url([9, 10, 11, 12]) } };
            var root = new Dictionary<string, object?> { ["version"] = version, ["header"] = header, ["entries"] = entries };
            if (version == 2) root["notes"] = notes;

            switch (mutation)
            {
                case "unknown-version": root["version"] = 99; break;
                case "missing-notes": root.Remove("notes"); break;
                case "notes-in-v1": root["version"] = 1; root["notes"] = notes; break;
                case "extra-property": root["unexpected"] = true; break;
                case "duplicate-note-id": notes.Add(new() { ["noteId"] = Identifier(65), ["envelope"] = Base64Url([2]) }); break;
                case "noncanonical-note-id": notes[0]["noteId"] = Identifier(65) + "="; break;
                case "empty-note-envelope": notes[0]["envelope"] = string.Empty; break;
                case "too-many-notes":
                    root["notes"] = Enumerable.Range(0, FileEncryptedVaultSnapshotReader.MaximumNotes + 1)
                        .Select(index => new Dictionary<string, object?> { ["noteId"] = Identifier(index + 1), ["envelope"] = Base64Url([1]) }).ToList();
                    break;
            }

            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(root));
            return new Replica(directory, path);
        }

        public ValueTask DisposeAsync() { System.IO.Directory.Delete(Directory, recursive: true); return ValueTask.CompletedTask; }
        private static string Identifier(int first) => Base64Url(Enumerable.Range(0, 16).Select(index => unchecked((byte)(first + index))).ToArray());
        private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
