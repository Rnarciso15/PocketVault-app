// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>«Enviar feedback» no Desktop só abre a página pública do servidor configurado (ADR-0096). Dados sintéticos.</summary>
public sealed class FeedbackLinkViewModelTests
{
    [Fact]
    public async Task Opens_the_public_form_of_the_configured_https_server_and_nothing_else()
    {
        var launcher = new TestLauncher(); string? status = null;
        var link = new FeedbackLinkViewModel(new Endpoints(new DesktopServerEndpoint(new Uri("https://cloud.example.test:8443/api/ignored?x=1#y"))), launcher, text => status = text);

        await link.OpenCommand.ExecuteAsync();

        Assert.Equal("https://cloud.example.test:8443/feedback/index.html?origem=desktop", launcher.LastUri?.AbsoluteUri);
        Assert.Equal(1, launcher.Opens);
        Assert.Null(status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://cloud.example.test/")]
    public async Task Without_an_https_server_it_explains_what_is_missing_and_opens_nothing(string? address)
    {
        var launcher = new TestLauncher(); string? status = null;
        var endpoint = address is null ? null : new DesktopServerEndpoint(new Uri(address));
        var link = new FeedbackLinkViewModel(new Endpoints(endpoint), launcher, text => status = text);

        await link.OpenCommand.ExecuteAsync();

        Assert.Equal(0, launcher.Opens);
        Assert.Contains("HTTPS", status);
        Assert.DoesNotContain("Configure", status);
    }

    [Fact]
    public async Task The_support_variant_opens_the_public_support_page_of_the_same_server()
    {
        var launcher = new TestLauncher(); string? status = null;
        var link = new FeedbackLinkViewModel(new Endpoints(new DesktopServerEndpoint(new Uri("https://cloud.example.test:8443/api/x"))), launcher, text => status = text,
            FeedbackLinkViewModel.SupportPath, "Falta o servidor para o suporte.");

        await link.OpenCommand.ExecuteAsync();

        Assert.Equal("https://cloud.example.test:8443/support/index.html?origem=desktop", launcher.LastUri?.AbsoluteUri);
        Assert.Null(status);
    }

    [Fact]
    public async Task A_launcher_failure_is_reported_without_details()
    {
        string? status = null;
        var link = new FeedbackLinkViewModel(new Endpoints(new DesktopServerEndpoint(new Uri("https://cloud.example.test/"))), new FailingLauncher(), text => status = text);

        await link.OpenCommand.ExecuteAsync();

        Assert.NotNull(status);
        Assert.DoesNotContain("synthetic-secret", status);
    }

    private sealed class Endpoints(DesktopServerEndpoint? value) : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(value);
        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class TestLauncher : IExternalUriLauncher
    {
        public int Opens { get; private set; }
        public Uri? LastUri { get; private set; }
        public void Open(Uri uri) { Opens++; LastUri = uri; }
    }

    private sealed class FailingLauncher : IExternalUriLauncher
    {
        public void Open(Uri uri) => throw new System.ComponentModel.Win32Exception("synthetic-secret");
    }
}
