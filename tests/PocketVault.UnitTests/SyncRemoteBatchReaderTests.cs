// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncRemoteBatchReaderTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Record = Guid.Parse("11112222-3333-4444-5555-666677778888");

    [Fact]
    public async Task ItBuildsOneLocalBatchFromHistoricalCiphertextsAndTombstones()
    {
        var reader = Reader($$"""{"storeVersion":"2","changes":[{"storeVersion":"1","recordType":"entries","recordId":"{{Record:D}}","revision":"7","isDeleted":false,"envelope":"AQ"},{"storeVersion":"2","recordType":"notes","recordId":"{{Record:D}}","revision":"8","isDeleted":true,"envelope":null}]}""");

        var batch = await reader.ReadAsync(Vault, 0);

        Assert.Equal(2, batch.Cursor);
        var active = batch.Mutations[0];
        Assert.Equal(VaultRecordType.Entry, active.RecordType);
        Assert.Equal(Record, active.RecordId);
        Assert.Equal(7, active.Revision);
        Assert.Equal([1], active.Envelope);
        Assert.False(active.IsDeleted);
        Assert.Equal(new SyncRemoteMutation(VaultRecordType.Note, Record, 8, null, true), batch.Mutations[1]);
    }

    [Fact]
    public async Task MissingHistoricalCiphertextRequiresAFullResynchronization()
    {
        var reader = Reader($$"""{"storeVersion":"1","changes":[{"storeVersion":"1","recordType":"entries","recordId":"{{Record:D}}","revision":"7","isDeleted":false}]}""");

        await Assert.ThrowsAsync<SyncResynchronizationRequiredException>(() => reader.ReadAsync(Vault, 0));
    }

    [Fact]
    public async Task NullEnvelopeFromTheServerMigrationAlsoRequiresAFullResynchronization()
    {
        var reader = Reader($$"""{"storeVersion":"1","changes":[{"storeVersion":"1","recordType":"entries","recordId":"{{Record:D}}","revision":"7","isDeleted":false,"envelope":null}]}""");

        await Assert.ThrowsAsync<SyncResynchronizationRequiredException>(() => reader.ReadAsync(Vault, 0));
    }

    private static SyncRemoteBatchReader Reader(string body)
    {
        var client = new HttpClient(new Handler(body)) { BaseAddress = new Uri("https://pocketvault.invalid/") };
        return new SyncRemoteBatchReader(new SyncChangeReader(client));
    }

    private sealed class Handler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
}
