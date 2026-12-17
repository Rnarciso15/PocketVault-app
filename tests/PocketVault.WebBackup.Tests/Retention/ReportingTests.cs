// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using PocketVault.WebBackup.Reporting;

namespace PocketVault.WebBackup.Tests.Retention;

public sealed class ReportingTests
{
    [Fact]
    public void Status_reporter_does_not_emit_untrusted_values()
    {
        var reporter = new BackupStatusReporter();
        var output = reporter.Format(new BackupStatusSnapshot("healthy token=synthetic-secret", null, false, 1, ["ok", "secret value"]));
        Assert.DoesNotContain("synthetic-secret", output, StringComparison.Ordinal);
        Assert.Contains("state=invalid", output, StringComparison.Ordinal);
        Assert.Contains("findings=ok,invalid", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Notifier_posts_only_sanitized_operation_and_code_to_injected_fake_handler()
    {
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new DiscordFailureNotifier(client);
        var webhook = new Uri("https://discord.com/api/webhooks/synthetic-token/synthetic-secret");

        await notifier.NotifyAsync(webhook, "restore bad", "SQL_RESTORE_FAILED token=secret", CancellationToken.None);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.DoesNotContain("synthetic-secret", handler.Body!, StringComparison.Ordinal);
        Assert.Contains("operation=redacted", handler.Body!, StringComparison.Ordinal);
        Assert.Contains("code=redacted", handler.Body!, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-token", handler.Body!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_webhook_makes_no_outbound_request()
    {
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        await new DiscordFailureNotifier(client).NotifyAsync(null, "backup", "FAILED", CancellationToken.None);
        Assert.Null(handler.Method);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Body { get; private set; }
        public Uri? Uri { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Uri = request.RequestUri;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
