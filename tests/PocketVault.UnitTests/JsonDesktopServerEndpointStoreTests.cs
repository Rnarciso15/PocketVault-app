// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.UnitTests;

public sealed class JsonDesktopServerEndpointStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(PocketVault.Core.Persistence.AppDataVaultPaths.Root, "tmp", "PocketVaultServerEndpointTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SavesOnlyTheChosenHttpsAddressAndLoadsItAgain()
    {
        var path = Path.Combine(_directory, "server.json");
        var store = new JsonDesktopServerEndpointStore(path);
        await store.SaveAsync(new DesktopServerEndpoint(new Uri("https://server.example.test/pocketvault/")));

        Assert.Equal("https://server.example.test/pocketvault/", (await store.LoadAsync())!.Address.AbsoluteUri);
        var text = await File.ReadAllTextAsync(path);
        Assert.Contains("serverUri", text);
        Assert.DoesNotContain("token", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("http://server.example.test/")]
    [InlineData("https://user:password@server.example.test/")]
    [InlineData("https://server.example.test/?token=not-allowed")]
    [InlineData("https://server.example.test/#fragment")]
    public async Task ProductionRejectsUnsafeOrAmbiguousAddresses(string value)
    {
        var store = new JsonDesktopServerEndpointStore(Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".json"));
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(new DesktopServerEndpoint(new Uri(value))));
    }

    [Fact]
    public async Task DevelopmentExceptionIsLimitedToLoopbackHttp()
    {
        var store = new JsonDesktopServerEndpointStore(Path.Combine(_directory, "development.json"), allowLoopbackHttp: true);
        await store.SaveAsync(new DesktopServerEndpoint(new Uri("http://localhost:7083/")));
        Assert.Equal("http://localhost:7083/", (await store.LoadAsync())!.Address.AbsoluteUri);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(new DesktopServerEndpoint(new Uri("http://server.example.test/"))));
    }

    [Fact]
    public async Task AFileWithUnknownFieldsIsIgnoredRatherThanInterpretedAsConfiguration()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "unknown.json");
        await File.WriteAllTextAsync(path, """{"serverUri":"https://server.example.test/","token":"not-a-secret-we-accept"}""");
        Assert.Null(await new JsonDesktopServerEndpointStore(path).LoadAsync());
    }

    [Fact]
    public async Task FreshInstallWithoutServerJsonHasNoEndpoint()
    {
        var path = Path.Combine(_directory, "missing", "server.json");

        Assert.Null(await new JsonDesktopServerEndpointStore(path).LoadAsync());
    }

    [Fact]
    public async Task HttpEndpointInExistingFileIsNotUsedForAccountActivation()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "http.json");
        await File.WriteAllTextAsync(path, """{"serverUri":"http://server.example.test/"}""");

        Assert.Null(await new JsonDesktopServerEndpointStore(path).LoadAsync());
    }

    public void Dispose() { if (Directory.Exists(_directory)) TestDirectory.Delete(_directory); }
}
