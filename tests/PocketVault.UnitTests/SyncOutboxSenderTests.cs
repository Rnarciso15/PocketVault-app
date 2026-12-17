// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncOutboxSenderTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");

    [Fact]
    public async Task SendsCreateUpdateAndDeleteWithTheirOriginalOutboxKeys()
    {
        var create = Item(VaultRecordType.Entry, SyncOperationKind.Create, 7, null, [1]);
        var update = Item(VaultRecordType.Note, SyncOperationKind.Update, 11, 10, [2]);
        var delete = Item(VaultRecordType.Document, SyncOperationKind.Delete, 13, 12, null);
        var repository = new QueueRepository([create, update, delete]);
        var sender = new SyncOutboxSender(repository,
            Writing([HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.NoContent], out var requests));

        var result = await sender.SendPendingAsync(Vault);

        Assert.Equal(new SyncOutboxDispatchResult(3, 0), result);
        Assert.All(repository.Items, item => Assert.Equal(SyncOutboxState.Applied, item.State));
        Assert.Equal([HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete], requests.Select(request => request.Method));
        Assert.Equal([create.IdempotencyKey, update.IdempotencyKey, delete.IdempotencyKey],
            requests.Select(request => request.IdempotencyKey));
    }

    [Fact]
    public async Task ConflictDoesNotBlockIndependentPendingOperations()
    {
        var conflict = Item(VaultRecordType.Entry, SyncOperationKind.Update, 7, 6, [1]);
        var after = Item(VaultRecordType.Note, SyncOperationKind.Create, 8, null, [2]);
        var repository = new QueueRepository([conflict, after]);
        var sender = new SyncOutboxSender(repository,
            Writing([HttpStatusCode.Conflict, HttpStatusCode.Created], out var requests));

        var result = await sender.SendPendingAsync(Vault);

        Assert.Equal(new SyncOutboxDispatchResult(1, 1), result);
        Assert.Equal(SyncOutboxState.Conflict, repository.Items[0].State);
        Assert.Equal(SyncOutboxState.Applied, repository.Items[1].State);
        Assert.Equal(2, requests.Count);
    }

    [Fact]
    public async Task ExistingConflictsRemainVisibleWhenThereIsNothingNewToSend()
    {
        var unresolved = Item(VaultRecordType.Note, SyncOperationKind.Update, 7, 6, [1]) with
        {
            State = SyncOutboxState.Conflict
        };
        var repository = new QueueRepository([unresolved]);
        var sender = new SyncOutboxSender(repository, Writing([], out var requests));

        var result = await sender.SendPendingAsync(Vault);

        Assert.Equal(new SyncOutboxDispatchResult(0, 1), result);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task TransportFailureLeavesTheCurrentAndFollowingOperationsPending()
    {
        var first = Item(VaultRecordType.Entry, SyncOperationKind.Create, 7, null, [1]);
        var following = Item(VaultRecordType.Note, SyncOperationKind.Create, 8, null, [2]);
        var repository = new QueueRepository([first, following]);
        var sender = new SyncOutboxSender(repository, Writing([HttpStatusCode.BadGateway], out var requests));

        await Assert.ThrowsAsync<SyncTransportException>(() => sender.SendPendingAsync(Vault));

        Assert.All(repository.Items, item => Assert.Equal(SyncOutboxState.Pending, item.State));
        Assert.Single(requests);
    }

    [Fact]
    public async Task InvalidLocalIntentDoesNotReachTheNetwork()
    {
        var invalid = Item(VaultRecordType.Entry, SyncOperationKind.Create, 7, null, null);
        var repository = new QueueRepository([invalid]);
        var sender = new SyncOutboxSender(repository, Writing([HttpStatusCode.Created], out var requests));

        await Assert.ThrowsAsync<SyncTransportException>(() => sender.SendPendingAsync(Vault));

        Assert.Empty(requests);
        Assert.Equal(SyncOutboxState.Pending, repository.Items[0].State);
    }

    private static SyncOutboxItem Item(VaultRecordType type, SyncOperationKind kind, long revision,
        long? expectedRevision, byte[]? envelope) =>
        new(Guid.NewGuid(), type, kind, Guid.NewGuid(), expectedRevision, revision, envelope, Guid.NewGuid(),
            DateTimeOffset.UtcNow);

    private static SyncRecordWriter Writing(IReadOnlyList<HttpStatusCode> statuses, out List<CapturedRequest> requests)
    {
        var captured = new List<CapturedRequest>();
        requests = captured;
        return new SyncRecordWriter(new HttpClient(new Handler(statuses, captured))
        {
            BaseAddress = new Uri("https://pocketvault.invalid/")
        });
    }

    private sealed record CapturedRequest(HttpMethod Method, Guid IdempotencyKey);

    private sealed class Handler(IReadOnlyList<HttpStatusCode> statuses, List<CapturedRequest> requests) : HttpMessageHandler
    {
        private int _next;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var status = statuses[_next++];
            requests.Add(new CapturedRequest(request.Method,
                Guid.Parse(request.Headers.GetValues("Idempotency-Key").Single())));
            if (status == HttpStatusCode.Conflict)
                return new HttpResponseMessage(status) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            if (status == HttpStatusCode.NoContent || !request.Method.Equals(HttpMethod.Post) && !request.Method.Equals(HttpMethod.Put))
                return new HttpResponseMessage(status);
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var recordId = root.TryGetProperty("recordId", out var bodyId)
                ? bodyId.GetString()
                : request.RequestUri!.Segments[^1].Trim('/');
            var acknowledgement = $$"""{"recordId":"{{recordId ?? Guid.Empty.ToString("D")}}","revision":"{{root.GetProperty("revision").GetString() ?? "0"}}"}""";
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(acknowledgement, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class QueueRepository(IReadOnlyList<SyncOutboxItem> items) : IVaultRepository
    {
        public List<SyncOutboxItem> Items { get; } = items.ToList();

        public Task<IReadOnlyList<SyncOutboxItem>> ReadSyncOutboxAsync(SyncOutboxState state = SyncOutboxState.Pending,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SyncOutboxItem>>(Items.Where(item => item.State == state)
                .Select(item => item with { Envelope = item.Envelope?.ToArray() }).ToArray());

        public Task MarkSyncIntentAsync(Guid operationId, SyncOutboxState state, CancellationToken cancellationToken = default)
        {
            var index = Items.FindIndex(item => item.OperationId == operationId);
            if (index < 0) throw new KeyNotFoundException();
            Items[index] = Items[index] with { State = state };
            return Task.CompletedTask;
        }

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
