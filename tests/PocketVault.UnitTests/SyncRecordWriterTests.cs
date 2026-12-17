// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncRecordWriterTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Record = Guid.Parse("11112222-3333-4444-5555-666677778888");
    private static readonly Guid IdempotencyKey = Guid.Parse("99990000-aaaa-bbbb-cccc-ddddeeeeffff");
    private static readonly Guid Content = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Theory]
    [InlineData(SyncRecordType.Entry, "entries")]
    [InlineData(SyncRecordType.Note, "notes")]
    [InlineData(SyncRecordType.Document, "documents")]
    public async Task CreateSendsTheEncryptedEnvelopeThroughTheClosedRoute(SyncRecordType type, string route)
    {
        var writer = Writing(HttpStatusCode.Created, Acknowledgement(Record, 7), null, out var requests);

        var result = await writer.CreateAsync(Vault, type, new SyncRecord(Record, 7, [1, 2, 250]),
            IdempotencyKey, documentContentId: type == SyncRecordType.Document ? Content : null);

        Assert.Equal(SyncWriteOutcome.Applied, result);
        var request = Assert.Single(requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"api/vaults/{Vault:D}/records/{route}", request.Path);
        Assert.Equal(IdempotencyKey.ToString("D"), request.IdempotencyKey);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(Record.ToString("D"), body.RootElement.GetProperty("recordId").GetString());
        Assert.Equal("7", body.RootElement.GetProperty("revision").GetString());
        Assert.Equal("AQL6", body.RootElement.GetProperty("envelope").GetString());
        if (type == SyncRecordType.Document) Assert.Equal(Content, body.RootElement.GetProperty("contentId").GetGuid());
    }

    [Fact]
    public async Task UpdateSendsCasAndTheNewRevisionAsCanonicalText()
    {
        var writer = Writing(HttpStatusCode.OK, Acknowledgement(Record, VaultRecordRevision.Maximum), null,
            out var requests);

        var result = await writer.UpdateAsync(Vault, SyncRecordType.Note, Record, 41,
            VaultRecordRevision.Maximum, [0, 255], IdempotencyKey);

        Assert.Equal(SyncWriteOutcome.Applied, result);
        var request = Assert.Single(requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal($"api/vaults/{Vault:D}/records/notes/{Record:D}", request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("41", body.RootElement.GetProperty("expectedRevision").GetString());
        Assert.Equal(VaultRecordRevision.Maximum.ToString(), body.RootElement.GetProperty("revision").GetString());
        Assert.Equal("AP8", body.RootElement.GetProperty("envelope").GetString());
    }

    [Fact]
    public async Task DocumentUpdateSendsTheCommittedContentReference()
    {
        var writer = Writing(HttpStatusCode.OK, Acknowledgement(Record, 7), null, out var requests);

        await writer.UpdateAsync(Vault, SyncRecordType.Document, Record, 6, 7, [1], IdempotencyKey,
            documentContentId: Content);

        using var body = JsonDocument.Parse(Assert.Single(requests).Body);
        Assert.Equal(Content, body.RootElement.GetProperty("contentId").GetGuid());
    }

    [Fact]
    public async Task DeleteSendsCasAndAcceptsOnlyNoContent()
    {
        var writer = Writing(HttpStatusCode.NoContent, string.Empty, null, out var requests);

        var result = await writer.DeleteAsync(Vault, SyncRecordType.Document, Record, 12, 13, IdempotencyKey);

        Assert.Equal(SyncWriteOutcome.Applied, result);
        var request = Assert.Single(requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal($"api/vaults/{Vault:D}/records/documents/{Record:D}", request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("12", body.RootElement.GetProperty("expectedRevision").GetString());
        Assert.Equal("13", body.RootElement.GetProperty("revision").GetString());
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("delete")]
    public async Task ConflictIsAnExplicitOutcomeAndItsBodyIsNotInterpreted(string operation)
    {
        var writer = Writing(HttpStatusCode.Conflict, "synthetic sensitive-looking response", null, out _);

        var result = operation switch
        {
            "create" => await writer.CreateAsync(Vault, SyncRecordType.Entry,
                new SyncRecord(Record, 7, [1]), IdempotencyKey),
            "update" => await writer.UpdateAsync(Vault, SyncRecordType.Entry, Record, 6, 7, [1],
                IdempotencyKey),
            _ => await writer.DeleteAsync(Vault, SyncRecordType.Entry, Record, 6, 7, IdempotencyKey)
        };

        Assert.Equal(SyncWriteOutcome.Conflict, result);
    }

    [Fact]
    public async Task ReusingTheOutboxKeyProducesTheSameRequest()
    {
        var writer = Writing(HttpStatusCode.Created, Acknowledgement(Record, 7), null, out var requests);
        var record = new SyncRecord(Record, 7, [1, 2, 3]);

        await writer.CreateAsync(Vault, SyncRecordType.Entry, record, IdempotencyKey);
        await writer.CreateAsync(Vault, SyncRecordType.Entry, record, IdempotencyKey);

        Assert.Equal(2, requests.Count);
        Assert.Equal(requests[0], requests[1]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not-json")]
    [InlineData("{\"recordId\":\"11112222-3333-4444-5555-666677778888\",\"revision\":7}")]
    [InlineData("{\"recordId\":\"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee\",\"revision\":\"7\"}")]
    [InlineData("{\"recordId\":\"11112222-3333-4444-5555-666677778888\",\"revision\":\"8\"}")]
    public async Task AContradictoryAcknowledgementIsRefused(string body)
    {
        var writer = Writing(HttpStatusCode.Created, body, null, out _);

        await Assert.ThrowsAsync<SyncTransportException>(() => writer.CreateAsync(Vault, SyncRecordType.Entry,
            new SyncRecord(Record, 7, [1]), IdempotencyKey));
    }

    [Fact]
    public async Task AnOversizedAcknowledgementIsRefusedBeforeItIsTrusted()
    {
        var writer = Writing(HttpStatusCode.Created, "{}", 1025, out _);

        await Assert.ThrowsAsync<SyncTransportException>(() => writer.CreateAsync(Vault, SyncRecordType.Entry,
            new SyncRecord(Record, 7, [1]), IdempotencyKey));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task AFailureDoesNotEchoThePathOrResponse(HttpStatusCode status)
    {
        var writer = Writing(status, "synthetic response that must not escape", null, out _);

        var failure = await Assert.ThrowsAsync<SyncTransportException>(() => writer.UpdateAsync(Vault,
            SyncRecordType.Entry, Record, 6, 7, [1], IdempotencyKey));

        Assert.DoesNotContain(Vault.ToString(), failure.Message);
        Assert.DoesNotContain(Record.ToString(), failure.Message);
        Assert.DoesNotContain("synthetic", failure.Message);
    }

    [Fact]
    public async Task InvalidInputsNeverReachTheNetwork()
    {
        var writer = Writing(HttpStatusCode.Created, Acknowledgement(Record, 7), null, out var requests);

        await Assert.ThrowsAsync<ArgumentException>(() => writer.CreateAsync(Guid.Empty, SyncRecordType.Entry,
            new SyncRecord(Record, 7, [1]), IdempotencyKey));
        await Assert.ThrowsAsync<ArgumentException>(() => writer.CreateAsync(Vault, SyncRecordType.Entry,
            new SyncRecord(Guid.Empty, 7, [1]), IdempotencyKey));
        await Assert.ThrowsAsync<ArgumentException>(() => writer.CreateAsync(Vault, SyncRecordType.Entry,
            new SyncRecord(Record, 7, [1]), Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => writer.CreateAsync(Vault, SyncRecordType.Document,
            new SyncRecord(Record, 7, [1]), IdempotencyKey));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.CreateAsync(Vault,
            (SyncRecordType)99, new SyncRecord(Record, 7, [1]), IdempotencyKey));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.CreateAsync(Vault,
            SyncRecordType.Entry, new SyncRecord(Record, 0, [1]), IdempotencyKey));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.CreateAsync(Vault,
            SyncRecordType.Entry, new SyncRecord(Record, 7, []), IdempotencyKey));
        await Assert.ThrowsAsync<ArgumentException>(() => writer.UpdateAsync(Vault, SyncRecordType.Entry,
            Record, 7, 7, [1], IdempotencyKey));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.DeleteAsync(Vault,
            SyncRecordType.Entry, Record, 0, 7, IdempotencyKey));
        Assert.Empty(requests);
    }

    private static string Acknowledgement(Guid recordId, long revision) =>
        $$"""{"recordId":"{{recordId:D}}","revision":"{{revision}}"}""";

    private static SyncRecordWriter Writing(HttpStatusCode status, string body, long? contentLength,
        out List<CapturedRequest> requests)
    {
        var captured = new List<CapturedRequest>();
        requests = captured;
        var client = new HttpClient(new StubHandler(status, body, contentLength, captured))
        {
            BaseAddress = new Uri("https://pocketvault.invalid/")
        };
        return new SyncRecordWriter(client);
    }

    [Fact]
    public async Task EveryWriteDeclaresTheClientCapabilityOnce()
    {
        var writer = Writing(HttpStatusCode.Created, Acknowledgement(Record, 7), null, out var requests);
        await writer.CreateAsync(Vault, SyncRecordType.Entry, new SyncRecord(Record, 7, [1]), IdempotencyKey);
        var updater = Writing(HttpStatusCode.OK, Acknowledgement(Record, 8), null, out var updates);
        await updater.UpdateAsync(Vault, SyncRecordType.Entry, Record, 7, 8, [1], IdempotencyKey);
        var deleter = Writing(HttpStatusCode.NoContent, string.Empty, null, out var deletes);
        await deleter.DeleteAsync(Vault, SyncRecordType.Entry, Record, 8, 9, IdempotencyKey);

        foreach (var request in requests.Concat(updates).Concat(deletes))
            Assert.Equal("1", request.Capability); // um só cabeçalho, valor «1»
    }

    private sealed record CapturedRequest(HttpMethod Method, string Path, string? IdempotencyKey, string Body,
        string? Capability = null);

    private sealed class StubHandler(HttpStatusCode status, string body, long? contentLength,
        List<CapturedRequest> requests) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            requests.Add(new CapturedRequest(request.Method, request.RequestUri!.PathAndQuery.TrimStart('/'),
                request.Headers.GetValues("Idempotency-Key").Single(), requestBody,
                request.Headers.TryGetValues(ClientCapability.HeaderName, out var capability) ? string.Join("|", capability) : null));
            var content = new StringContent(body, Encoding.UTF8, "application/json");
            if (contentLength is not null) content.Headers.ContentLength = contentLength;
            return new HttpResponseMessage(status) { Content = content };
        }
    }
}
