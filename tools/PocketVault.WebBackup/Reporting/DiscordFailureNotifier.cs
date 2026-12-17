// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http.Json;

namespace PocketVault.WebBackup.Reporting;

public sealed class DiscordFailureNotifier(HttpClient httpClient)
{
    private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    public async Task NotifyAsync(Uri? webhook, string operation, string errorCode, CancellationToken cancellationToken)
    {
        if (webhook is null) return;
        if (webhook.Scheme != Uri.UriSchemeHttps || webhook.Host is not ("discord.com" or "discordapp.com")
            || !webhook.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal))
            throw new InvalidOperationException("The notification endpoint is not an allowed Discord webhook.");
        var safeOperation = Sanitize(operation);
        var safeCode = Sanitize(errorCode);
        try
        {
            using var response = await _httpClient.PostAsJsonAsync(webhook, new
            {
                content = $"PocketVault Web backup failed. operation={safeOperation} code={safeCode}"
            }, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException("The failure notification was rejected.");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            throw new InvalidOperationException("The failure notification could not be delivered.");
        }
    }

    private static string Sanitize(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 48
            || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '_' and not '-'))
            return "redacted";
        return value;
    }
}
