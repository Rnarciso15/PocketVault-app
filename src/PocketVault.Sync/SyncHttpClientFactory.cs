// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.Sync;

/// <summary>Cria o cliente HTTP fechado usado exclusivamente pela sincronização Desktop.</summary>
public static class SyncHttpClientFactory
{
    public static HttpClient Create(Uri serverBaseAddress, ISyncCredentialProvider credentials,
        HttpMessageHandler? transport = null)
    {
        ArgumentNullException.ThrowIfNull(serverBaseAddress);
        ArgumentNullException.ThrowIfNull(credentials);
        if (!serverBaseAddress.IsAbsoluteUri || serverBaseAddress.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("A sync endpoint must use HTTPS.", nameof(serverBaseAddress));

        var inner = transport ?? new HttpClientHandler { AllowAutoRedirect = false };
        var bearer = new SyncBearerHandler(credentials) { InnerHandler = inner };
        var retry = new SyncReadRetryHandler { InnerHandler = bearer };
        return new HttpClient(retry, disposeHandler: true)
        {
            BaseAddress = serverBaseAddress,
            Timeout = TimeSpan.FromSeconds(15)
        };
    }
}
