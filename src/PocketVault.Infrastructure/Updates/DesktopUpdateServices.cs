// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http;
using PocketVault.Application.Updates;

namespace PocketVault.Infrastructure.Updates;

/// <summary>Serviços de atualização compostos sem expor o transporte HTTP à App.</summary>
public sealed class DesktopUpdateServices : IDisposable
{
    private readonly HttpClient _client;

    private DesktopUpdateServices(HttpClient client, IUpdateFeed feed, IUpdatePackageDownloader downloader,
        IUpdateInstallerHandoff installerHandoff)
    {
        _client = client;
        Feed = feed;
        Downloader = downloader;
        InstallerHandoff = installerHandoff;
    }

    public IUpdateFeed Feed { get; }
    public IUpdatePackageDownloader Downloader { get; }
    public IUpdateInstallerHandoff InstallerHandoff { get; }

    public static DesktopUpdateServices Create(UpdateSigningKeyRing keyRing, IUpdateProcessHost processHost,
        Func<Task> exitApplication)
    {
        ArgumentNullException.ThrowIfNull(keyRing);
        ArgumentNullException.ThrowIfNull(processHost);
        ArgumentNullException.ThrowIfNull(exitApplication);
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, MaxConnectionsPerServer = 1 })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        try
        {
            var reader = new SignedUpdateManifestReader(keyRing);
            var feed = new HttpUpdateFeed(client, reader);
            return new DesktopUpdateServices(client, feed, new UpdatePackageDownloader(feed, reader),
                new UpdateInstallerHandoff(keyRing, processHost, exitApplication));
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public void Dispose() => _client.Dispose();
}
