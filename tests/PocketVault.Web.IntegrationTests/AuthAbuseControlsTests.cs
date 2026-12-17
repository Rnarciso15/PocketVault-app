// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Hosting;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Controlos de abuso da auditoria de 2026-11-18 (I1, I2 e menores). Sem base de dados.</summary>
public sealed class AuthAbuseControlsTests
{
    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void One_origin_exhausts_its_own_bucket_below_the_account_limit_and_other_origins_are_unaffected()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var guard = new TotpOriginGuard(clock);
        var account = Guid.NewGuid();
        for (var i = 0; i < TotpPolicy.MaximumFailures - 1; i++)
        {
            Assert.False(guard.IsBlocked("a", account));
            guard.RecordFailure("a", account);
        }
        Assert.True(guard.IsBlocked("a", account));
        Assert.False(guard.IsBlocked("b", account));
        Assert.False(guard.IsBlocked("a", Guid.NewGuid()));
        clock.Now += TotpPolicy.LockDuration;
        Assert.False(guard.IsBlocked("a", account));
    }

    [Fact]
    public void The_origin_guard_cannot_be_configured_to_reach_the_account_limit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TotpOriginGuard(maximumFailures: TotpPolicy.MaximumFailures));
    }

    [Fact]
    public void Password_failures_add_a_growing_capped_delay_without_a_hard_lock_and_reset_on_success()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var failures = new PasswordFailureDelay(clock);
        const string email = "victim@example.test";
        for (var i = 0; i < PasswordFailureDelay.FreeAttempts; i++)
        {
            Assert.Equal(TimeSpan.Zero, failures.CurrentDelay(email));
            failures.RecordFailure(email);
        }
        Assert.Equal(TimeSpan.Zero, failures.CurrentDelay(email));
        failures.RecordFailure(email);
        var first = failures.CurrentDelay(email);
        failures.RecordFailure(email);
        var second = failures.CurrentDelay(email);
        Assert.Equal(PasswordFailureDelay.BaseDelay, first);
        Assert.True(second > first);
        for (var i = 0; i < 50; i++) failures.RecordFailure(email);
        Assert.Equal(PasswordFailureDelay.MaximumDelay, failures.CurrentDelay(email));
        Assert.Equal(TimeSpan.Zero, failures.CurrentDelay("someone-else@example.test"));
        failures.Reset(email);
        Assert.Equal(TimeSpan.Zero, failures.CurrentDelay(email));
        for (var i = 0; i < 10; i++) failures.RecordFailure(email);
        clock.Now += PasswordFailureDelay.Memory;
        Assert.Equal(TimeSpan.Zero, failures.CurrentDelay(email));
    }

    [Fact]
    public async Task The_password_delay_is_applied_through_the_injected_waiter()
    {
        TimeSpan waited = TimeSpan.Zero;
        var failures = new PasswordFailureDelay(delay: (span, _) => { waited = span; return Task.CompletedTask; });
        for (var i = 0; i < PasswordFailureDelay.FreeAttempts + 2; i++) failures.RecordFailure("a@example.test");
        await failures.WaitAsync("a@example.test", CancellationToken.None);
        Assert.True(waited > TimeSpan.Zero);
    }

    [Fact]
    public void A_script_cannot_create_more_unverified_accounts_than_the_origin_limit_in_the_window_and_refunds_failures()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var limiter = new UnverifiedRegistrationOriginLimiter(3, TimeSpan.FromDays(7), clock);
        Assert.True(limiter.TryReserve("1.2.3.4"));
        Assert.True(limiter.TryReserve("1.2.3.4"));
        Assert.True(limiter.TryReserve("1.2.3.4"));
        Assert.False(limiter.TryReserve("1.2.3.4"));
        Assert.True(limiter.TryReserve("5.6.7.8"));
        limiter.Release("1.2.3.4");
        Assert.True(limiter.TryReserve("1.2.3.4"));
        clock.Now += TimeSpan.FromDays(7);
        Assert.True(limiter.TryReserve("1.2.3.4"));
    }

    [Fact]
    public void Concurrent_reservations_never_exceed_the_origin_limit()
    {
        var limiter = new UnverifiedRegistrationOriginLimiter(5, TimeSpan.FromDays(7));
        var granted = 0;
        Parallel.For(0, 200, _ => { if (limiter.TryReserve("1.2.3.4")) Interlocked.Increment(ref granted); });
        Assert.Equal(5, granted);
    }

    [Fact]
    public void The_pool_alert_fires_above_seventy_percent_once_per_cooldown_without_personal_data()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var sink = new CapturingLogger<UnverifiedPoolAlert>();
        var alert = new UnverifiedPoolAlert(sink, clock);
        Assert.False(alert.Evaluate(69, 100));
        Assert.True(alert.Evaluate(70, 100));
        Assert.False(alert.Evaluate(95, 100));
        clock.Now += TimeSpan.FromMinutes(11);
        Assert.True(alert.Evaluate(95, 100));
        Assert.Equal(2, sink.Messages.Count);
        Assert.All(sink.Messages, message => Assert.DoesNotContain("@", message, StringComparison.Ordinal));
    }

    [Fact]
    public void The_origin_limiter_stays_bounded_and_evicts_the_oldest_origins_when_none_has_expired()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var limiter = new UnverifiedRegistrationOriginLimiter(2, TimeSpan.FromDays(7), clock, maximumOrigins: 10);
        for (var i = 0; i < 100; i++)
        {
            clock.Now += TimeSpan.FromSeconds(1);
            Assert.True(limiter.TryReserve("origin-" + i));
        }

        Assert.True(limiter.OriginCount <= 10, $"A memória do limitador cresceu para {limiter.OriginCount} origens.");
        // Os mais recentes mantêm o contador; só os mais antigos foram descartados.
        Assert.True(limiter.TryReserve("origin-99"));
        Assert.False(limiter.TryReserve("origin-99"));
    }

    [Fact]
    public async Task A_confirmation_that_throws_returns_the_reservation_and_a_refusal_keeps_it_returned()
    {
        var limiter = new UnverifiedRegistrationOriginLimiter(1, TimeSpan.FromDays(7));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            limiter.RunReservedAsync<int>("1.2.3.4", () => throw new InvalidOperationException("synthetic failure")));
        Assert.Null(await limiter.RunReservedAsync<int>("1.2.3.4", () => Task.FromResult<int?>(null)));

        Assert.Equal(7, await limiter.RunReservedAsync<int>("1.2.3.4", () => Task.FromResult<int?>(7)));
        // A criação com sucesso gasta a reserva; o pedido seguinte da mesma origem já não passa e não chama a confirmação.
        var called = false;
        Assert.Null(await limiter.RunReservedAsync<int>("1.2.3.4", () => { called = true; return Task.FromResult<int?>(8); }));
        Assert.False(called);
    }

    [Fact]
    public void The_pool_usage_is_read_at_most_once_per_interval_and_never_during_the_alert_cooldown()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var alert = new UnverifiedPoolAlert(new CapturingLogger<UnverifiedPoolAlert>(), clock);
        Assert.True(alert.TryBeginEvaluation());
        Assert.False(alert.TryBeginEvaluation());
        clock.Now += TimeSpan.FromSeconds(61);
        Assert.True(alert.TryBeginEvaluation());
        Assert.True(alert.Evaluate(90, 100));
        clock.Now += TimeSpan.FromSeconds(61);
        Assert.False(alert.TryBeginEvaluation());
        clock.Now += TimeSpan.FromMinutes(10);
        Assert.True(alert.TryBeginEvaluation());
    }

    [Fact]
    public async Task Concurrent_confirmations_start_a_single_pool_usage_read_per_interval()
    {
        var alert = new UnverifiedPoolAlert(new CapturingLogger<UnverifiedPoolAlert>());
        var started = 0;
        await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(() => { if (alert.TryBeginEvaluation()) Interlocked.Increment(ref started); })));
        Assert.Equal(1, started);
    }

    [Fact]
    public void Account_limits_validate_the_per_origin_settings()
    {
        Assert.Equal(5, new AccountLimitsOptions().Validate().MaxUnverifiedPerOrigin);
        Assert.Throws<InvalidOperationException>(() => (new AccountLimitsOptions { MaxUnverifiedPerOrigin = 0 }).Validate());
        Assert.Throws<InvalidOperationException>(() => (new AccountLimitsOptions { UnverifiedOriginWindowHours = 0 }).Validate());
    }

    [Fact]
    public async Task Hsts_lasts_one_year_without_preload_and_subdomains_only_when_configured()
    {
        foreach (var (include, expected) in new[] { (null, "max-age=31536000"), ("true", "max-age=31536000; includeSubDomains") })
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            if (include is not null) builder.Configuration["PocketVault:Hsts:IncludeSubDomains"] = include;
            builder.Services.AddHsts(options => HstsConfiguration.Configure(options, builder.Configuration));
            await using var app = builder.Build();
            app.UseHsts();
            app.MapGet("/", () => Results.Ok());
            await app.StartAsync();
            using var client = app.GetTestClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://vault.example/");
            using var response = await client.SendAsync(request);
            var header = Assert.Single(response.Headers.GetValues("Strict-Transport-Security"));
            Assert.Equal(expected, header);
            Assert.DoesNotContain("preload", header, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("/login", true)]
    [InlineData("/api/auth/session", true)]
    public async Task Cross_origin_isolation_headers_are_set_on_every_route(string path, bool opener)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);

        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Resource-Policy")));
        if (opener) Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Opener-Policy")));
        else Assert.False(response.Headers.Contains("Cross-Origin-Opener-Policy"));
    }

    [Fact]
    public void New_log_templates_never_carry_email_token_password_or_secret_placeholders()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "PocketVault.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var forbidden = new Regex(@"\{@?(Email|EmailAddress|Token|Password|Secret|Code|RecoveryCode|Cookie|Authorization)\b[^}]*\}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var logCall = new Regex(@"\.Log(Trace|Debug|Information|Warning|Error|Critical)\(|LoggerMessage\(", RegexOptions.CultureInvariant);
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root!.FullName, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!logCall.IsMatch(lines[i])) continue;
                // A chamada pode ocupar linhas seguintes até ao fim da instrução.
                var statement = string.Join(' ', lines.Skip(i).Take(4));
                var end = statement.IndexOf(';', StringComparison.Ordinal);
                if (end >= 0) statement = statement[..end];
                if (forbidden.IsMatch(statement)) offenders.Add($"{Path.GetRelativePath(root.FullName, file)}:{i + 1}");
            }
        }
        Assert.True(offenders.Count == 0, "Placeholders sensíveis em templates de log: " + string.Join(", ", offenders));
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
