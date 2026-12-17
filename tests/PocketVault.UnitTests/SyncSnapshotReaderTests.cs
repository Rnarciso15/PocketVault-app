// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncSnapshotReaderTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Snapshot = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Record = Guid.Parse("11112222-3333-4444-5555-666677778888");

    [Fact]
    public async Task ItCreatesAndReadsTheSameTypedSnapshotPage()
    {
        var reader = Reader(
            $$"""{"snapshotId":"{{Snapshot:D}}","storeVersion":"7","expiresUtc":"2026-10-02T12:00:00.0000000+00:00"}""",
            $$"""{"storeVersion":"7","snapshotId":"{{Snapshot:D}}","records":[{"recordType":"notes","recordId":"{{Record:D}}","revision":"9","envelope":"AQ"}],"hasMore":false}""");

        var snapshot = await reader.CreateAsync(Vault);
        var page = await reader.ReadPageAsync(Vault, snapshot, 0);

        Assert.Equal(Snapshot, snapshot.SnapshotId);
        Assert.Equal(7, snapshot.StoreVersion);
        Assert.False(page.HasMore);
        var record = Assert.Single(page.Mutations);
        Assert.Equal(VaultRecordType.Note, record.RecordType);
        Assert.Equal(Record, record.RecordId);
        Assert.Equal(9, record.Revision);
        Assert.Equal([1], record.Envelope);
        Assert.False(record.IsDeleted);
    }

    [Fact]
    public async Task ItRejectsAPageForAnotherSnapshotBeforeItCanReachStorage()
    {
        var reader = Reader("""{"snapshotId":"8f3c2b10-9a44-4d01-8c6e-2b5a10f9d743","storeVersion":"7","expiresUtc":"2026-10-02T12:00:00.0000000+00:00"}""",
            """{"storeVersion":"7","snapshotId":"7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743","records":[],"hasMore":false}""");
        var snapshot = await reader.CreateAsync(Vault);

        await Assert.ThrowsAsync<SyncTransportException>(() => reader.ReadPageAsync(Vault, snapshot, 0));
    }

    [Fact]
    public async Task AnAdvertisedOversizedSnapshotPageIsRefused()
    {
        var body = $$"""{"storeVersion":"7","snapshotId":"{{Snapshot:D}}","records":[],"hasMore":false}""";
        using var http = new HttpClient(new OversizedPageHandler(body)) { BaseAddress = new Uri("https://pocketvault.invalid/") };
        var reader = new SyncSnapshotReader(http);

        await Assert.ThrowsAsync<SyncTransportException>(() => reader.ReadPageAsync(Vault,
            new SyncSnapshot(Snapshot, 7, DateTimeOffset.UtcNow.AddMinutes(1)), 0));
    }

    [Fact]
    public async Task ADisappearedSnapshotDoesNotBecomeAnEmptyLocalVault()
    {
        var client = new HttpClient(new Handler(["{}"], HttpStatusCode.NotFound)) { BaseAddress = new Uri("https://pocketvault.invalid/") };
        var reader = new SyncSnapshotReader(client);

        await Assert.ThrowsAsync<SyncSnapshotExpiredException>(() => reader.ReadPageAsync(Vault,
            new SyncSnapshot(Snapshot, 7, DateTimeOffset.UtcNow.AddMinutes(1)), 0));
    }

    private static SyncSnapshotReader Reader(string create, string page) =>
        new(new HttpClient(new Handler([create, page], HttpStatusCode.OK)) { BaseAddress = new Uri("https://pocketvault.invalid/") });

    private sealed class Handler(IReadOnlyList<string> bodies, HttpStatusCode status) : HttpMessageHandler
    {
        private int _index;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = bodies[Math.Min(_index++, bodies.Count - 1)];
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class OversizedPageHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new StringContent(body, Encoding.UTF8, "application/json");
            content.Headers.ContentLength = 32L * 1024 * 1024 + 1;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
