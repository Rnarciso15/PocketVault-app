// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PocketVault.Web.Auth;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// ADR-0063, modo observação. O filtro só conta: a resposta de uma escrita é a mesma com o cabeçalho, sem ele,
/// malformado ou com a telemetria a falhar. Um anfitrião mínimo em memória (sem SQL, sem dados reais).
/// </summary>
public sealed class ClientCapabilityObservationTests
{
    private const string Header = "X-PV-Client-Capability";

    private sealed class Recorder : IClientCapabilitySink
    {
        public List<(string Surface, string Operation, string RecordType, string Declared)> Seen { get; } = [];
        public void Record(string surface, string operation, string recordType, string declared) =>
            Seen.Add((surface, operation, recordType, declared));
    }

    private sealed class Throwing : IClientCapabilitySink
    {
        public void Record(string surface, string operation, string recordType, string declared) =>
            throw new InvalidOperationException("synthetic telemetry outage");
    }

    private static async Task<HttpClient> StartAsync(IClientCapabilitySink? sink, bool withObservation = true)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        if (sink is not null) builder.Services.AddSingleton(sink);
        var app = builder.Build();
        // Simula o middleware de sessão: o esquema autenticado vem de um cabeçalho de teste.
        app.Use((context, next) =>
        {
            context.Items[WebAuthKeys.AuthenticationScheme] = context.Request.Headers["X-Test-Scheme"].ToString() switch
            {
                "desktop" => AccountAuthenticationScheme.DesktopBearer,
                "web" => AccountAuthenticationScheme.WebCookie,
                _ => null
            };
            return next();
        });
        var group = app.MapGroup("/api/vaults/{vaultId:guid}/records/{recordType:regex(^(entries|notes|documents)$)}");
        RouteHandlerBuilder Add(RouteHandlerBuilder route) => withObservation ? route.ObserveClientCapability() : route;
        Add(group.MapPost("", () => Results.Json(new { ok = "created" }, statusCode: 201)));
        Add(group.MapPut("/{recordId:guid}", () => Results.Json(new { ok = "updated" })));
        Add(group.MapDelete("/{recordId:guid}", () => Results.NoContent()));
        await app.StartAsync();
        return app.GetTestClient();
    }

    private static string Path(string type = "entries", string? record = null) =>
        $"/api/vaults/{Guid.Parse("11111111-2222-3333-4444-555555555555"):D}/records/{type}" + (record is null ? "" : "/" + record);

    private const string RecordId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";

    private static HttpRequestMessage Request(HttpMethod method, string path, string? scheme, params (string, string)[] headers)
    {
        var request = new HttpRequestMessage(method, path);
        if (scheme is not null) request.Headers.Add("X-Test-Scheme", scheme);
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        if (method != HttpMethod.Delete) request.Content = new StringContent("{}");
        return request;
    }

    [Theory]
    [InlineData(null, "absent")]
    [InlineData("1", "1")]
    [InlineData("0", "0")]
    [InlineData("7", "newer")]
    [InlineData("abc", "invalid")]
    [InlineData("-1", "invalid")]
    [InlineData("01", "invalid")]
    [InlineData("1.0", "invalid")]
    [InlineData("1,1", "repeated")]
    [InlineData("123456789", "excessive")]
    public async Task EveryWriteIsCountedAndTheResponseNeverDependsOnTheHeader(string? value, string label)
    {
        var recorder = new Recorder();
        using var client = await StartAsync(recorder);
        using var withoutHeader = await client.SendAsync(Request(HttpMethod.Post, Path(), "desktop"));
        using var response = await client.SendAsync(value is null
            ? Request(HttpMethod.Post, Path(), "desktop")
            : Request(HttpMethod.Post, Path(), "desktop", (Header, value)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(await withoutHeader.Content.ReadAsStringAsync(), await response.Content.ReadAsStringAsync());
        Assert.Equal(label, recorder.Seen[^1].Declared);
        Assert.Equal(("desktop", "create", "entries"), (recorder.Seen[^1].Surface, recorder.Seen[^1].Operation, recorder.Seen[^1].RecordType));
    }

    [Fact]
    public async Task ARepeatedHeaderIsRepeatedNotTheFirstValue()
    {
        var recorder = new Recorder();
        using var client = await StartAsync(recorder);
        var request = Request(HttpMethod.Put, Path(record: RecordId), "web");
        request.Headers.TryAddWithoutValidation(Header, "1");
        request.Headers.TryAddWithoutValidation(Header, "1");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("repeated", recorder.Seen[^1].Declared);
    }

    [Fact]
    public async Task WebDesktopAndUnauthenticatedWritesAreTellApart()
    {
        var recorder = new Recorder();
        using var client = await StartAsync(recorder);
        foreach (var scheme in new string?[] { "web", "desktop", null })
            using (await client.SendAsync(Request(HttpMethod.Delete, Path(record: RecordId), scheme))) { }

        Assert.Equal(["web", "desktop", "other"], recorder.Seen.Select(s => s.Surface));
        Assert.All(recorder.Seen, s => Assert.Equal("delete", s.Operation));
    }

    [Theory]
    [InlineData("entries")]
    [InlineData("notes")]
    [InlineData("documents")]
    public async Task OnlyTheClosedRecordTypesBecomeLabels(string type)
    {
        var recorder = new Recorder();
        using var client = await StartAsync(recorder);
        using var response = await client.SendAsync(Request(HttpMethod.Post, Path(type), "web"));
        Assert.Equal(type, recorder.Seen[^1].RecordType);
    }

    [Fact]
    public async Task TelemetryFailureDoesNotChangeTheOutcomeOfALegitimateWrite()
    {
        using var broken = await StartAsync(new Throwing());
        using var baseline = await StartAsync(sink: null, withObservation: false);
        foreach (var (method, path) in new[] { (HttpMethod.Post, Path()), (HttpMethod.Put, Path(record: RecordId)), (HttpMethod.Delete, Path(record: RecordId)) })
        {
            using var observed = await broken.SendAsync(Request(method, path, "desktop", (Header, "1")));
            using var plain = await baseline.SendAsync(Request(method, path, "desktop"));
            Assert.Equal(plain.StatusCode, observed.StatusCode);
            Assert.Equal(await plain.Content.ReadAsStringAsync(), await observed.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task AnOldClientWithoutTheHeaderIsNeverRefusedInThisPhase()
    {
        var recorder = new Recorder();
        using var client = await StartAsync(recorder);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete })
        {
            using var response = await client.SendAsync(Request(method, method == HttpMethod.Post ? Path() : Path(record: RecordId), "web"));
            Assert.NotEqual((HttpStatusCode)426, response.StatusCode);
            Assert.True(response.IsSuccessStatusCode);
        }
        Assert.All(recorder.Seen, s => Assert.Equal("absent", s.Declared));
    }

    [Fact]
    public async Task TheDefaultMeterEmitsOnlyClosedLowCardinalityTags()
    {
        var measurements = new List<Dictionary<string, object?>>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == ClientCapabilityMetrics.MeterName) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            measurements.Add(tags.ToArray().ToDictionary(t => t.Key, t => t.Value)));
        listener.Start();

        using var client = await StartAsync(sink: null);
        using (await client.SendAsync(Request(HttpMethod.Post, Path(), "desktop", (Header, "secret-token-like-value-xyz")))) { }

        var tags = Assert.Single(measurements);
        Assert.Equal(["declared", "operation", "record_type", "surface"], tags.Keys.Order());
        Assert.Equal("excessive", tags["declared"]);
        Assert.DoesNotContain(tags.Values, v => v is string s && (s.Contains("secret") || s.Contains(RecordId) || s.Contains("11111111")));
    }
}
