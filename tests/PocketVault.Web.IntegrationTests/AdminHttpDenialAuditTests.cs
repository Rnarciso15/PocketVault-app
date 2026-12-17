// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Administration;

namespace PocketVault.Web.IntegrationTests;

public sealed class AdminHttpDenialAuditTests
{
    [Theory]
    [InlineData("HttpsRejected", "https_rejected")]
    [InlineData("CustomerCredentialsRejected", "customer_credentials_rejected")]
    [InlineData("PayloadTooLarge", "payload_too_large")]
    [InlineData("MalformedRequest", "malformed_request")]
    [InlineData("AuthenticationRequired", "authentication_required")]
    [InlineData("PermissionDenied", "permission_denied")]
    [InlineData("RecentMfaRequired", "recent_mfa_required")]
    [InlineData("CsrfRejected", "csrf_rejected")]
    [InlineData("RateLimited", "rate_limited")]
    public async Task Closed_catalog_persists_only_the_defined_event(string name, string persisted)
    {
        var store = new RecordingStore();
        var context = Context(store, new CapturedLogger());
        await RecordAsync(context, name);
        var row = Assert.Single(store.Rows);
        Assert.Equal(persisted, row.Event);
        Assert.Null(row.Administrator);
        Assert.NotEqual(Guid.Empty, row.Correlation);
        Assert.Equal(9, Enum.GetValues(EventType()).Length);
    }

    [Fact]
    public async Task Same_request_has_one_attempt_even_while_the_first_write_is_pending()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new RecordingStore { Pending = pending.Task };
        var context = Context(store, new CapturedLogger());
        var administrator = Guid.NewGuid();
        var first = RecordAsync(context, "PermissionDenied", administrator);
        await RecordAsync(context, "CsrfRejected", administrator);
        pending.SetResult();
        await first;
        Assert.Equal(administrator, Assert.Single(store.Rows).Administrator);
        await RecordAsync(Context(store, new CapturedLogger()), "PermissionDenied", administrator);
        Assert.Equal(2, store.Rows.Count);
        Assert.NotEqual(store.Rows[0].Correlation, store.Rows[1].Correlation);
    }

    [Fact]
    public async Task Failure_keeps_denial_and_logs_only_safe_values_with_original_correlation()
    {
        var logger = new CapturedLogger();
        var store = new RecordingStore { Fail = true };
        var context = Context(store, logger);
        context.Request.Path = "/synthetic-sensitive-path";
        context.Request.QueryString = new("?password=synthetic-secret");
        context.Request.Headers.Authorization = "Bearer synthetic-secret";
        context.Request.Headers.Cookie = "synthetic-cookie=synthetic-secret";
        context.Request.Method = "SYNTHETIC-METHOD";
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("synthetic-sensitive-body"));
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("192.0.2.123");
        context.TraceIdentifier = "synthetic-sensitive-trace";
        context.Response.StatusCode = 403;
        await context.Response.WriteAsync("original-denial");
        await RecordAsync(context, "PermissionDenied");
        await RecordAsync(context, "MalformedRequest");
        var row = Assert.Single(store.Rows);
        var log = Assert.Single(logger.Entries);
        Assert.Equal(4402, log.Event.Id);
        Assert.Null(log.Exception);
        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.Contains(row.Correlation.ToString(), log.Message);
        Assert.Contains("permission_denied", log.Message);
        Assert.DoesNotContain("synthetic", log.Message);
        Assert.DoesNotContain("192.0.2.123", log.Message);
        Assert.DoesNotContain("SYNTHETIC", log.Message);
        Assert.Equal(403, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        Assert.Equal("original-denial", await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task Undefined_enum_value_is_rejected_before_store_access()
    {
        var store = new RecordingStore();
        var context = Context(store, new CapturedLogger());
        var method = Recorder();
        var exception = await Record.ExceptionAsync(async () =>
            await (Task)method.Invoke(null, [context, Enum.ToObject(EventType(), int.MaxValue), null])!);
        if (exception is TargetInvocationException invocation) exception = invocation.InnerException;
        Assert.IsType<ArgumentOutOfRangeException>(exception);
        Assert.Empty(store.Rows);
    }

    private static DefaultHttpContext Context(RecordingStore store, CapturedLogger logger)
    {
        var services = new ServiceCollection().AddSingleton<IAdminIdentityStore>(store)
            .AddSingleton<ILoggerFactory>(new SingleLoggerFactory(logger)).BuildServiceProvider();
        return new DefaultHttpContext { RequestServices = services, Response = { Body = new MemoryStream() } };
    }

    // A fronteira HTTP mantém os helpers internos; os testes exercitam a operação sem ampliar a API pública.
    private static Type EventType() => typeof(AdminHttpDenialEvent);
    private static MethodInfo Recorder()
    {
        var type = Assert.IsAssignableFrom<Type>(typeof(Program).Assembly.GetType("PocketVault.Web.Administration.AdminHttpDenialAudit"));
        return Assert.IsAssignableFrom<MethodInfo>(type.GetMethod("RecordAsync", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
    }
    private static Task RecordAsync(HttpContext context, string name, Guid? administrator = null) =>
        (Task)Recorder().Invoke(null, [context, Enum.Parse(EventType(), name), administrator])!;

    private sealed class RecordingStore : IAdminIdentityStore
    {
        public List<(Guid? Administrator, string Event, Guid Correlation)> Rows { get; } = [];
        public bool Fail { get; init; }
        public Task? Pending { get; init; }
        public async Task RecordHttpDenialAsync(Guid? administratorId, AdminHttpDenialEvent eventType, Guid correlationId, CancellationToken ct)
        {
            Rows.Add((administratorId, eventType.ToPersistedName(), correlationId));
            if (Pending is not null) await Pending.WaitAsync(ct);
            if (Fail) throw new InvalidOperationException("synthetic-sensitive-exception");
        }
        public Task RecordCustomerReadAsync(Guid administratorId, Guid accountId, Guid correlationId, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> LoginAsync(string login, string password, string code, CancellationToken ct) => throw new NotSupportedException();
        public Task<AdminSession?> ResolveAsync(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> StepUpAsync(string token, string password, string code, CancellationToken ct) => throw new NotSupportedException();
        public Task RevokeAsync(string token, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class CapturedLogger : ILogger
    {
        public List<(LogLevel Level, EventId Event, Exception? Exception, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, eventId, exception, formatter(state, exception)));
    }
    private sealed class SingleLoggerFactory(ILogger logger) : ILoggerFactory
    {
        public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();
        public ILogger CreateLogger(string categoryName) => logger;
        public void Dispose() { }
    }
}
