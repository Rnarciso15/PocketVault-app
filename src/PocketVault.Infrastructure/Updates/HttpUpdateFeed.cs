// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http;
using PocketVault.Application.Updates;

namespace PocketVault.Infrastructure.Updates;

public sealed class HttpUpdateFeed
    (HttpClient client, SignedUpdateManifestReader manifestReader, TimeSpan? timeout = null) : IUpdateFeed
{
    public const string ManifestUrl = "https://github.com/Rnarciso15/PocketVault-Downloads/releases/latest/download/PocketVaultUpdate.json";
    public const string SignatureUrl = ManifestUrl + ".sig";
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly SignedUpdateManifestReader _manifestReader = manifestReader ?? throw new ArgumentNullException(nameof(manifestReader));
    private readonly TimeSpan _timeout = ValidateTimeout(timeout ?? DefaultTimeout);

    public async Task<UpdateRelease?> CheckAsync(CancellationToken cancellationToken)
    {
        if (!_manifestReader.HasTrustedKeys) throw new UpdateFeedUnavailableException();
        using var timeout = new CancellationTokenSource(_timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var manifest = await ReadAsync(new Uri(ManifestUrl), SignedUpdateManifestReader.MaximumManifestBytes, linked.Token)
                .ConfigureAwait(false);
            var signature = await ReadAsync(new Uri(SignatureUrl), SignedUpdateManifestReader.MaximumSignatureBytes, linked.Token)
                .ConfigureAwait(false);
            return _manifestReader.Read(manifest, signature);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UpdateFeedUnavailableException();
        }
    }

    internal async Task<(byte[] Manifest, byte[] Signature)> ReadSignedMetadataAsync(CancellationToken cancellationToken)
    {
        if (!_manifestReader.HasTrustedKeys) throw new UpdateFeedUnavailableException();
        using var timeout = new CancellationTokenSource(_timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var manifest = await ReadAsync(new Uri(ManifestUrl), SignedUpdateManifestReader.MaximumManifestBytes, linked.Token)
                .ConfigureAwait(false);
            var signature = await ReadAsync(new Uri(SignatureUrl), SignedUpdateManifestReader.MaximumSignatureBytes, linked.Token)
                .ConfigureAwait(false);
            return (manifest, signature);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UpdateFeedUnavailableException();
        }
    }

    internal async Task<HttpResponseMessage> SendPackageRequestAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            return await UpdateHttpTransport.SendGetAsync(_client, uri, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            throw new UpdateFeedUnavailableException();
        }
    }

    internal static Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int maximumBytes, CancellationToken cancellationToken) =>
        UpdateHttpTransport.ReadBoundedAsync(response, maximumBytes, cancellationToken);

    internal static bool IsApprovedUri(Uri uri) => UpdateHttpTransport.IsApprovedUri(uri);

    private async Task<byte[]> ReadAsync(Uri uri, int maximumBytes, CancellationToken cancellationToken)
    {
        using var response = await UpdateHttpTransport.SendGetAsync(_client, uri, cancellationToken).ConfigureAwait(false);
        return await UpdateHttpTransport.ReadBoundedAsync(response, maximumBytes, cancellationToken).ConfigureAwait(false);
    }

    private static TimeSpan ValidateTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        return timeout;
    }
}
