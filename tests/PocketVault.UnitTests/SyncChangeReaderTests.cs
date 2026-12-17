// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Text;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

/// <summary>
/// O leitor da história. Fala fechado: uma resposta que não corresponda ao contrato é recusada, em
/// vez de ser interpretada com boa vontade.
/// </summary>
public sealed class SyncChangeReaderTests
{
    private static readonly Guid Vault = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
    private static readonly Guid Record = Guid.Parse("11112222-3333-4444-5555-666677778888");

    [Fact]
    public async Task APageIsReadAsTheServerDescribesIt()
    {
        var reader = Reading(HttpStatusCode.OK, $$"""
            {"storeVersion":"4","changes":[
              {"storeVersion":"2","recordType":"entries","recordId":"{{Record:D}}","revision":"8112995004117201","isDeleted":false},
              {"storeVersion":"3","recordType":"notes","recordId":"{{Record:D}}","revision":"4611686018427387904","isDeleted":true},
              {"storeVersion":"4","recordType":"documents","recordId":"{{Record:D}}","revision":"17","isDeleted":false}]}
            """, out var requests);

        var page = await reader.ReadAsync(Vault, 1);

        Assert.Equal($"api/vaults/{Vault:D}/changes?since=1", requests.Single());
        Assert.Equal(4, page.StoreVersion);
        Assert.Equal([2L, 3L, 4L], page.Changes.Select(change => change.StoreVersion));
        Assert.Equal([SyncRecordType.Entry, SyncRecordType.Note, SyncRecordType.Document], page.Changes.Select(change => change.RecordType));
        Assert.Equal([false, true, false], page.Changes.Select(change => change.IsDeleted));

        // The top of the revision range survives, which is why revisions travel as text.
        Assert.Equal(VaultRecordRevision.Maximum, page.Changes[1].Revision);
    }

    [Fact]
    public async Task AGoneAnswerMeansTheHistoryWasCompactedAndAFullResynchronizationIsNeeded()
    {
        var reader = Reading(HttpStatusCode.Gone, """{"error":"resync-required"}""", out _);

        await Assert.ThrowsAsync<SyncResynchronizationRequiredException>(() => reader.ReadAsync(Vault, 5));
    }

    [Fact]
    public async Task ACursorAdvancesToTheLastChangeAndStopsAtTheHead()
    {
        var page = await Reading(HttpStatusCode.OK, $$"""
            {"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"entries","recordId":"{{Record:D}}","revision":"7","isDeleted":false}]}
            """, out _).ReadAsync(Vault, 4);

        Assert.Equal(5, page.NextCursor(4));
        Assert.True(page.HasMore(4));

        var caughtUp = await Reading(HttpStatusCode.OK, """{"storeVersion":"9","changes":[]}""", out _).ReadAsync(Vault, 9);
        Assert.Equal(9, caughtUp.NextCursor(9));
        Assert.False(caughtUp.HasMore(9));
    }

    [Fact]
    public async Task APageWithAGapInStoreVersionsIsRefused()
    {
        var reader = Reading(HttpStatusCode.OK, $$"""
            {"storeVersion":"4","changes":[
              {"storeVersion":"2","recordType":"entries","recordId":"{{Record:D}}","revision":"1","isDeleted":true},
              {"storeVersion":"4","recordType":"notes","recordId":"{{Record:D}}","revision":"2","isDeleted":true}]}
            """, out _);

        await Assert.ThrowsAsync<SyncTransportException>(() => reader.ReadAsync(Vault, 1));
    }

    [Fact]
    public async Task AnEmptyPageCannotClaimAHeadBeyondTheRequestedCursor()
    {
        var reader = Reading(HttpStatusCode.OK, """{"storeVersion":"9","changes":[]}""", out _);

        await Assert.ThrowsAsync<SyncTransportException>(() => reader.ReadAsync(Vault, 1));
    }

    [Fact]
    public async Task APageLargerThanTheResponseCountLimitIsRefused()
    {
        var changes = string.Join(',', Enumerable.Range(1, 17).Select(version =>
            $$"""{"storeVersion":"{{version}}","recordType":"entries","recordId":"{{Record:D}}","revision":"{{version}}","isDeleted":true}"""));
        var body = $$"""{"storeVersion":"17","changes":[{{changes}}]}""";

        await Assert.ThrowsAsync<SyncTransportException>(() =>
            Reading(HttpStatusCode.OK, body, out _).ReadAsync(Vault, 0));
    }

    [Fact]
    public async Task AnAdvertisedOversizedPageIsRefused()
    {
        var body = """{"storeVersion":"0","changes":[]}""";
        var reader = Reading(HttpStatusCode.OK, body, out _, declaredLength: 32L * 1024 * 1024 + 1);

        await Assert.ThrowsAsync<SyncTransportException>(() => reader.ReadAsync(Vault, 0));
    }

    [Fact]
    public async Task AnEmptyVaultReadsAsPositionZero()
    {
        var page = await Reading(HttpStatusCode.OK, """{"storeVersion":"0","changes":[]}""", out _).ReadAsync(Vault, 0);

        Assert.Equal(0, page.StoreVersion);
        Assert.Empty(page.Changes);
        Assert.False(page.HasMore(0));
    }

    [Fact]
    public async Task AnActiveChangeCarriesOnlyItsCanonicalEncryptedEnvelope()
    {
        var page = await Reading(HttpStatusCode.OK, $$"""
            {"storeVersion":"1","changes":[{"storeVersion":"1","recordType":"entries","recordId":"{{Record:D}}","revision":"7","isDeleted":false,"envelope":"AQL6"}]}
            """, out _).ReadAsync(Vault, 0);

        Assert.Equal([1, 2, 250], Assert.Single(page.Changes).Envelope);
    }

    /// <summary>
    /// A ordem e os limites são verificados. Isto não deteta um servidor malicioso — ele pode omitir
    /// ou recuar a história à vontade (ADR-0031) — deteta uma resposta que se contradiz a si própria.
    /// </summary>
    [Theory]
    [InlineData("""{"storeVersion":"3","changes":[{"storeVersion":"4","recordType":"entries","recordId":"11112222-3333-4444-5555-666677778888","revision":"7","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"1","recordType":"entries","recordId":"11112222-3333-4444-5555-666677778888","revision":"7","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"3","recordType":"entries","recordId":"11112222-3333-4444-5555-666677778888","revision":"7","isDeleted":false},{"storeVersion":"3","recordType":"notes","recordId":"11112222-3333-4444-5555-666677778888","revision":"8","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"folders","recordId":"11112222-3333-4444-5555-666677778888","revision":"7","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"entries","recordId":"not-a-guid","revision":"7","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"entries","recordId":"00000000-0000-0000-0000-000000000000","revision":"7","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"entries","recordId":"11112222-3333-4444-5555-666677778888","revision":"0","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"entries","recordId":"11112222-3333-4444-5555-666677778888","revision":"4611686018427387905","isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"entries","recordId":"11112222-3333-4444-5555-666677778888","revision":7,"isDeleted":false}]}""")]
    [InlineData("""{"storeVersion":"9","changes":[{"storeVersion":"5","recordType":"entries","recordId":"11112222-3333-4444-5555-666677778888","revision":"7"}]}""")]
    [InlineData("""{"storeVersion":9,"changes":[]}""")]
    [InlineData("""{"storeVersion":"09","changes":[]}""")]
    [InlineData("""{"storeVersion":"-1","changes":[]}""")]
    [InlineData("""{"storeVersion":"9"}""")]
    [InlineData("""{"changes":[]}""")]
    [InlineData("""{"storeVersion":"9","changes":{}}""")]
    [InlineData("[]")]
    [InlineData("not json at all")]
    public async Task AContradictoryAnswerIsRefused(string body)
    {
        await Assert.ThrowsAsync<SyncTransportException>(() => Reading(HttpStatusCode.OK, body, out _).ReadAsync(Vault, 1));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task AFailureIsOneGenericOutcome(HttpStatusCode status)
    {
        var failure = await Assert.ThrowsAsync<SyncTransportException>(
            () => Reading(status, "{}", out _).ReadAsync(Vault, 0));

        // Nothing from the response reaches the message: no body, no path, no identifier.
        Assert.DoesNotContain(Vault.ToString(), failure.Message);
        Assert.DoesNotContain("changes", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnUnusableRequestNeverReachesTheNetwork()
    {
        var reader = Reading(HttpStatusCode.OK, """{"storeVersion":"0","changes":[]}""", out var requests);

        await Assert.ThrowsAsync<ArgumentException>(() => reader.ReadAsync(Guid.Empty, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadAsync(Vault, -1));
        Assert.Empty(requests);
    }

    private static SyncChangeReader Reading(HttpStatusCode status, string body, out List<string> requests,
        long? declaredLength = null)
    {
        var captured = new List<string>();
        requests = captured;
        var client = new HttpClient(new StubHandler(status, body, captured, declaredLength))
        {
            BaseAddress = new Uri("https://pocketvault.invalid/")
        };
        return new SyncChangeReader(client);
    }

    private sealed class StubHandler(HttpStatusCode status, string body, List<string> requests, long? declaredLength) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add(request.RequestUri!.PathAndQuery.TrimStart('/'));
            var content = new StringContent(body, Encoding.UTF8, "application/json");
            if (declaredLength is not null) content.Headers.ContentLength = declaredLength;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = content
            });
        }
    }
}
