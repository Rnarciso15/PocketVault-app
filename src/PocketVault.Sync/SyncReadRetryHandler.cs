// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;

namespace PocketVault.Sync;

/// <summary>Repete apenas leituras GET idempotentes perante falhas transitórias.</summary>
public sealed class SyncReadRetryHandler : DelegatingHandler
{
    public const int MaximumAttempts = 3;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Method != HttpMethod.Get) return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        for (var attempt = 1; ; attempt++)
        {
            using var retry = CloneGet(request);
            var response = await base.SendAsync(retry, cancellationToken).ConfigureAwait(false);
            if (attempt >= MaximumAttempts || !Transient(response.StatusCode)) return response;
            response.Dispose();
            var delayMilliseconds = (100 * attempt) + RandomNumberGenerator.GetInt32(0, 101);
            await Task.Delay(TimeSpan.FromMilliseconds(delayMilliseconds), cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool Transient(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout
        or (HttpStatusCode)429 || ((int)status >= 500 && (int)status <= 599);

    private static HttpRequestMessage CloneGet(HttpRequestMessage source)
    {
        var clone = new HttpRequestMessage(HttpMethod.Get, source.RequestUri);
        foreach (var header in source.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return clone;
    }
}
