// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using PocketVault.Application.Accounts;
using PocketVault.Application.Sharing;
using PocketVault.Core.Vaults;
using PocketVault.Sync;
using Xunit;

namespace PocketVault.UnitTests;

/// <summary>Transporte Desktop da partilha (ADR-0100): distingue «funcionalidade desligada no servidor» de «serviço indisponível».</summary>
public sealed class DesktopSharingGatewayTests
{
    private static readonly DesktopAccountCredential Credential = new(Guid.NewGuid(), "synthetic-token", DateTimeOffset.UtcNow.AddMinutes(10));

    [Fact]
    public async Task A_404_on_the_feature_probe_means_sharing_is_disabled_on_the_server_not_that_the_service_is_down()
    {
        using var gateway = new DesktopSharingGateway(new Endpoint(), new Handler(HttpStatusCode.NotFound));
        var error = await Assert.ThrowsAsync<SharingException>(() => gateway.GetAccountAsync(Credential, CancellationToken.None));
        Assert.Equal("sharing-disabled", error.Code);
    }

    [Fact]
    public async Task A_server_error_on_the_feature_probe_stays_service_unavailable()
    {
        using var gateway = new DesktopSharingGateway(new Endpoint(), new Handler(HttpStatusCode.InternalServerError));
        await Assert.ThrowsAsync<AccountGatewayUnavailableException>(() => gateway.GetAccountAsync(Credential, CancellationToken.None));
    }

    private sealed class Endpoint : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult<DesktopServerEndpoint?>(new DesktopServerEndpoint(new Uri("https://cloud.example.test/")));
        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Handler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(status));
    }
}
