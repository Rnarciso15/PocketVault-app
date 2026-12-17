// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Security;

namespace PocketVault.Web.Infrastructure.Security;

/// <summary>
/// Destino fixo no código (nenhum URL vem do cliente nem da configuração), sem cookies nem redirecionamentos, resposta
/// limitada, tempos curtos e <c>Add-Padding</c>. O prefixo é validado antes e nunca vai para logs.
/// </summary>
public sealed class PwnedRangeRelay(HttpClient http, Uri? endpoint = null) : IPwnedRangeRelay
{
    public const string DefaultEndpoint = "https://api.pwnedpasswords.com/range/";
    private const int MaximumBytes = 2 * 1024 * 1024;
    private readonly Uri _endpoint = endpoint ?? new Uri(DefaultEndpoint);

    public static bool IsValidPrefix(string? prefix) => prefix is { Length: 5 } && prefix.All(Uri.IsHexDigit);

    public async Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken)
    {
        if (!IsValidPrefix(prefix)) throw new ArgumentException("Prefixo inválido.", nameof(prefix));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_endpoint, prefix.ToUpperInvariant()));
        request.Headers.Add("Add-Padding", "true");
        request.Headers.UserAgent.ParseAdd("PocketVault");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("O serviço de verificação não respondeu.");
        if (response.Content.Headers.ContentLength > MaximumBytes) throw new InvalidDataException("Resposta demasiado grande.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaximumBytes) throw new InvalidDataException("Resposta demasiado grande.");
            buffer.Write(chunk, 0, read);
        }
        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
