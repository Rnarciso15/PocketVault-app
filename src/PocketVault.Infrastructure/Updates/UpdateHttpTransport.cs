// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;

namespace PocketVault.Infrastructure.Updates;

internal static class UpdateHttpTransport
{
    private const int MaximumRedirects = 3;
    private const int BufferSize = 64 * 1024;

    public static async Task<HttpResponseMessage> SendGetAsync(HttpClient client, Uri initialUri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var current = initialUri;
        for (var redirects = 0; ; redirects++)
        {
            if (!IsApprovedUri(current)) throw new InvalidDataException("O destino do feed não é permitido.");
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            var responseUri = response.RequestMessage?.RequestUri;
            if (responseUri is not null && Uri.Compare(responseUri, current, UriComponents.AbsoluteUri,
                    UriFormat.UriEscaped, StringComparison.Ordinal) != 0)
            {
                response.Dispose();
                throw new InvalidDataException("O handler HTTP seguiu um redirecionamento não validado.");
            }

            if (!IsRedirect(response.StatusCode))
            {
                if (!response.IsSuccessStatusCode)
                {
                    response.Dispose();
                    throw new HttpRequestException("O servidor de atualizações não devolveu sucesso.");
                }
                return response;
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (redirects >= MaximumRedirects || location is null) throw new InvalidDataException("O redirecionamento do feed não é válido.");
            current = location.IsAbsoluteUri ? location : new Uri(current, location);
        }
    }

    public static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int maximumBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.Content.Headers.ContentLength is long declaredLength && declaredLength > maximumBytes)
            throw new InvalidDataException("A resposta de atualização excede o limite.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream(Math.Min(maximumBytes, response.Content.Headers.ContentLength is long length
            ? (int)Math.Max(0, length) : BufferSize));
        var chunk = new byte[BufferSize];
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > maximumBytes) throw new InvalidDataException("A resposta de atualização excede o limite.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    public static bool IsApprovedUri(Uri uri) => uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment)
        && (string.Equals(uri.IdnHost, "github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.IdnHost, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    private static bool IsRedirect(HttpStatusCode statusCode) => statusCode is HttpStatusCode.MovedPermanently
        or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect
        or HttpStatusCode.PermanentRedirect;
}
