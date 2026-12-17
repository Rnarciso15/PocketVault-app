// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http.Headers;
using PocketVault.Application.Security;

namespace PocketVault.Sync;

/// <summary>
/// Consulta o intervalo do Pwned Passwords (ADR-0113). Só envia o prefixo de 5 caracteres; pede enchimento (<c>Add-Padding</c>)
/// para esconder o tamanho do resultado; sem cookies, sem credenciais, <c>User-Agent</c> genérico, resposta limitada em tamanho
/// e timeout curto. Qualquer falha lança (falha fechada: nunca devolve «segura»). Só é construído por ação explícita do utilizador.
/// </summary>
public sealed class PwnedRangeClient : IPwnedRangeSource
{
    public const string DefaultEndpoint = "https://api.pwnedpasswords.com/range/";
    private const int MaximumBytes = 2 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly Uri _endpoint;

    public PwnedRangeClient(HttpClient? http = null, Uri? endpoint = null)
    {
        _http = http ?? new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
        _endpoint = endpoint ?? new Uri(DefaultEndpoint);
    }

    public async Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken)
    {
        if (!PwnedPasswordChecker.IsValidPrefix(prefix)) throw new ArgumentException("Prefixo inválido.", nameof(prefix));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_endpoint, prefix.ToUpperInvariant()));
        request.Headers.Add("Add-Padding", "true");
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("PocketVault", null));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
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
