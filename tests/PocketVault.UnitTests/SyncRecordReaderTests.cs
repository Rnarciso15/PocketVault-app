// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

public sealed class SyncRecordReaderTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Record = Guid.Parse("11112222-3333-4444-5555-666677778888");

    [Theory]
    [InlineData(SyncRecordType.Entry, "entries")]
    [InlineData(SyncRecordType.Note, "notes")]
    [InlineData(SyncRecordType.Document, "documents")]
    public async Task AnActiveEncryptedRecordIsReadThroughTheClosedRoute(SyncRecordType type, string route)
    {
        var envelope = new byte[] { 1, 2, 3, 250 };
        var encoded = Convert.ToBase64String(envelope).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var reader = Reading(HttpStatusCode.OK,
            $$"""{"recordId":"{{Record:D}}","revision":"4611686018427387904","envelope":"{{encoded}}"}""",
            null, out var requests);

        var result = await reader.ReadAsync(Vault, type, Record);

        Assert.Equal($"api/vaults/{Vault:D}/records/{route}/{Record:D}", requests.Single());
        Assert.Equal(Record, result.RecordId);
        Assert.Equal(4611686018427387904L, result.Revision);
        Assert.Equal(envelope, result.Envelope);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("not-json")]
    [InlineData("{\"recordId\":\"11112222-3333-4444-5555-666677778888\",\"revision\":\"7\"}")]
    [InlineData("{\"recordId\":\"11112222-3333-4444-5555-666677778888\",\"revision\":7,\"envelope\":\"AQ\"}")]
    [InlineData("{\"recordId\":\"11112222-3333-4444-5555-666677778888\",\"revision\":\"0\",\"envelope\":\"AQ\"}")]
    [InlineData("{\"recordId\":\"11112222-3333-4444-5555-666677778888\",\"revision\":\"7\",\"envelope\":\"\"}")]
    [InlineData("{\"recordId\":\"11112222-3333-4444-5555-666677778888\",\"revision\":\"7\",\"envelope\":\"AQ==\"}")]
    [InlineData("{\"recordId\":\"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee\",\"revision\":\"7\",\"envelope\":\"AQ\"}")]
    public async Task AContradictoryRecordIsRefused(string body)
    {
        await Assert.ThrowsAsync<SyncTransportException>(() =>
            Reading(HttpStatusCode.OK, body, null, out _).ReadAsync(Vault, SyncRecordType.Entry, Record));
    }

    [Fact]
    public async Task AnEnvelopeOverTheTypeLimitIsRefusedBeforeItIsReturned()
    {
        var encoded = Convert.ToBase64String(new byte[SyncEnvelopeLimits.DocumentBytes + 1])
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var body = $$"""{"recordId":"{{Record:D}}","revision":"7","envelope":"{{encoded}}"}""";

        await Assert.ThrowsAsync<SyncTransportException>(() => Reading(HttpStatusCode.OK, body, null, out _)
            .ReadAsync(Vault, SyncRecordType.Document, Record));
    }

    [Fact]
    public async Task AnAdvertisedOversizedBodyIsRefusedWithoutReadingIt()
    {
        await Assert.ThrowsAsync<SyncTransportException>(() => Reading(HttpStatusCode.OK, "{}", long.MaxValue, out _)
            .ReadAsync(Vault, SyncRecordType.Entry, Record));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task AFailureDoesNotEchoThePathOrResponse(HttpStatusCode status)
    {
        var failure = await Assert.ThrowsAsync<SyncTransportException>(() =>
            Reading(status, "synthetic response that must not escape", null, out _)
                .ReadAsync(Vault, SyncRecordType.Entry, Record));

        Assert.DoesNotContain(Vault.ToString(), failure.Message);
        Assert.DoesNotContain(Record.ToString(), failure.Message);
        Assert.DoesNotContain("synthetic", failure.Message);
    }

    [Fact]
    public async Task InvalidIdentifiersAndTypesNeverReachTheNetwork()
    {
        var reader = Reading(HttpStatusCode.OK, "{}", null, out var requests);

        await Assert.ThrowsAsync<ArgumentException>(() => reader.ReadAsync(Guid.Empty, SyncRecordType.Entry, Record));
        await Assert.ThrowsAsync<ArgumentException>(() => reader.ReadAsync(Vault, SyncRecordType.Entry, Guid.Empty));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadAsync(Vault, (SyncRecordType)99, Record));
        Assert.Empty(requests);
    }

    private static SyncRecordReader Reading(HttpStatusCode status, string body, long? contentLength,
        out List<string> requests)
    {
        var captured = new List<string>();
        requests = captured;
        var client = new HttpClient(new StubHandler(status, body, contentLength, captured))
        {
            BaseAddress = new Uri("https://pocketvault.invalid/")
        };
        return new SyncRecordReader(client);
    }

    private sealed class StubHandler(HttpStatusCode status, string body, long? contentLength, List<string> requests)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            requests.Add(request.RequestUri!.PathAndQuery.TrimStart('/'));
            var content = new StringContent(body, Encoding.UTF8, "application/json");
            if (contentLength is not null) content.Headers.ContentLength = contentLength;
            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }
    }
}
