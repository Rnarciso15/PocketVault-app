// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace PocketVault.Web.IntegrationTests;

public sealed class UnhandledExceptionLoggingTests
{
    [Fact]
    public async Task HandledRequestExceptionsDoNotWriteExceptionDetailsToLogsOrResponse()
    {
        const string marker = "synthetic-secret-marker";
        using var logs = new CaptureLoggerProvider();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/api/test/unhandled-exception");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain(marker, body, StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Entries, entry => entry.Message.Contains(marker, StringComparison.Ordinal)
            || entry.Exception?.ToString().Contains(marker, StringComparison.Ordinal) == true);
        Assert.DoesNotContain(logs.Entries, entry => entry.Exception is not null);

        var failure = Assert.Single(logs.Entries, entry => entry.Category == "PocketVault.UnhandledRequest");
        Assert.Equal(4403, failure.EventId.Id);
        Assert.Null(failure.Exception);
        Assert.StartsWith("Unhandled request failure. Trace ", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-password-value", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-vault-field", failure.Message, StringComparison.Ordinal);
    }

    private sealed class CaptureLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();
        public IReadOnlyCollection<LogEntry> Entries => _entries.ToArray();
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(categoryName, _entries);
        public void Dispose() { }

        private sealed class CaptureLogger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new LogEntry(category, eventId, formatter(state, exception), exception));
        }
    }

    private sealed record LogEntry(string Category, EventId EventId, string Message, Exception? Exception);
}
