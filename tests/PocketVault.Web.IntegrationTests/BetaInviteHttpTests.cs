// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Registo por convite e administração do beta (ADR-0078) de ponta a ponta sobre HTTP e SQL Server descartável. Dados sintéticos.</summary>
public sealed class BetaInviteHttpTests : IAsyncLifetime
{
    private const string Password = "Synthetic invited account password 2026!";
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly FakeAdminIdentity _admin = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _logs = new();
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => logging.AddProvider(new CapturingLoggerProvider(_logs)));
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = _fixture.ConnectionString,
                ["VaultReplica:Path"] = null,
                // Os testes comparam leituras consecutivas; a cache própria tem testes unitários.
                ["PocketVault:Admin:StorageReconciliationCacheSeconds"] = "0"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<SqlServerConnectionProvider>();
                services.AddSingleton(new SqlServerConnectionProvider(_fixture.ConnectionString));
                services.RemoveAll<IAdminIdentityStore>();
                services.AddSingleton<IAdminIdentityStore>(_admin);
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Link_delivery_returns_the_link_once_with_the_code_only_in_the_fragment_and_replaying_never_creates_another()
    {
        using var admin = await AdminAsync();
        var key = Guid.NewGuid();

        using var created = await admin.PostAsync("/api/admin/beta/invites", new { delivery = "link", label = "amiga da Ana" }, key);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var link = body.GetProperty("link").GetString()!;
        Assert.Matches("^https://pocketvault\\.pt/vault#invite=[A-Za-z0-9_-]{43}$", link);
        Assert.DoesNotContain("?", link);
        var code = link[(link.IndexOf("invite=", StringComparison.Ordinal) + 7)..];

        using var replay = await admin.PostAsync("/api/admin/beta/invites", new { delivery = "link", label = "amiga da Ana" }, key);
        var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(replayBody.GetProperty("replayed").GetBoolean());
        Assert.Equal(JsonValueKind.Null, replayBody.GetProperty("link").ValueKind);
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM account_invites"));

        using var listed = await admin.GetAsync("/api/admin/beta/invites");
        var listing = await listed.Content.ReadAsStringAsync();
        Assert.DoesNotContain(code, listing);
        Assert.Contains("\"status\":\"pending\"", listing);
        Assert.Equal(0, await CountAsync($"SELECT COUNT(*) FROM account_invites WHERE CONVERT(varchar(64),code_hash,2)=N'{code}'"));
        var audit = await admin.GetAsync("/api/admin/beta/audit");
        Assert.DoesNotContain(code, await audit.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Email_delivery_queues_one_message_never_returns_the_link_and_never_stores_the_address()
    {
        using var admin = await AdminAsync();

        using var created = await admin.PostAsync("/api/admin/beta/invites", new { email = "Convidada@Example.Invalid", label = "email" }, Guid.NewGuid());
        var text = await created.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.DoesNotContain("#invite=", text);
        Assert.DoesNotContain("example.invalid", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM transactional_email_outbox WHERE state='pending' AND account_id IS NULL"));
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM account_invites WHERE label LIKE N'%@%'"));
    }

    [Fact]
    public async Task A_full_email_queue_returns_a_clear_error_to_the_administrator_and_creates_no_invite()
    {
        using var admin = await AdminAsync();
        using var first = await admin.PostAsync("/api/admin/beta/invites", new { email = "queue@example.invalid" }, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        await ExecuteAsync("""
            ;WITH n AS(SELECT TOP(1000) ROW_NUMBER() OVER(ORDER BY(SELECT NULL)) r FROM sys.all_objects a CROSS JOIN sys.all_objects b),
            source AS(SELECT TOP(1) payload,created_utc,expires_utc,next_attempt_utc FROM dbo.transactional_email_outbox ORDER BY created_utc)
            INSERT INTO dbo.transactional_email_outbox(message_id,account_id,payload,state,attempts,created_utc,expires_utc,next_attempt_utc,failure_code)
            SELECT NEWID(),NULL,source.payload,'pending',0,source.created_utc,source.expires_utc,source.next_attempt_utc,NULL FROM n CROSS JOIN source;
            """);

        using var full = await admin.PostAsync("/api/admin/beta/invites", new { email = "queue2@example.invalid" }, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, full.StatusCode);
        Assert.Contains("email-queue-full", await full.Content.ReadAsStringAsync());
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM account_invites"));
    }

    [Fact]
    public async Task Public_registration_requires_a_valid_invite_and_all_refusals_look_alike()
    {
        using var admin = await AdminAsync();
        var revoked = await CreateLinkInviteAsync(admin);
        var spent = await CreateLinkInviteAsync(admin);
        using var revokedList = await admin.GetAsync("/api/admin/beta/invites");
        var items = await revokedList.Content.ReadFromJsonAsync<JsonElement[]>();
        Assert.Equal(2, items!.Length);
        var revokedId = await InviteIdAsync(revoked);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/admin/beta/invites/{revokedId}/revoke", new { }, null)).StatusCode);
        await RegisterFullyAsync(spent, "first@example.invalid");
        await ExecuteAsync("UPDATE account_invites SET expires_utc=DATEADD(minute,5,created_utc), created_utc=DATEADD(day,-30,created_utc)");

        var refusals = new List<(HttpStatusCode, string)>();
        foreach (var code in new[] { "", revoked, spent, "A".PadRight(43, 'A'), "short", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_') })
        {
            using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
            using var response = await BeginAsync(client, $"x{refusals.Count}@example.invalid", code);
            refusals.Add((response.StatusCode, await response.Content.ReadAsStringAsync()));
        }

        Assert.All(refusals, refusal => Assert.Equal(HttpStatusCode.BadRequest, refusal.Item1));
        Assert.Single(refusals.Select(refusal => refusal.Item2).Distinct());
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM accounts"));
    }

    [Fact]
    public async Task A_valid_invite_registers_a_working_account_with_its_own_vault_in_three_steps()
    {
        using var admin = await AdminAsync();
        var code = await CreateLinkInviteAsync(admin);

        await RegisterFullyAsync(code, "invited@example.invalid");

        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM accounts WHERE email_normalized=N'INVITED@EXAMPLE.INVALID' AND status=1"));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM vault_memberships WHERE role=1"));
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM account_invites WHERE used_utc IS NOT NULL"));
        using var summary = await admin.GetAsync("/api/admin/beta/summary");
        var json = await summary.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, json.GetProperty("activeAccounts").GetInt32());
        Assert.Equal(1, json.GetProperty("unverifiedAccounts").GetInt32());
        Assert.Equal(0, json.GetProperty("verifiedAccounts").GetInt32());
        Assert.Equal(100, json.GetProperty("maxUnverifiedAccounts").GetInt32());
        Assert.Equal(1, json.GetProperty("usedInvites").GetInt32());
        Assert.Equal(0, json.GetProperty("pendingInvites").GetInt32());
    }

    [Fact]
    public async Task Limits_and_the_emergency_stop_are_applied_audited_and_need_a_recent_mfa()
    {
        _admin.Session = Session(AdminPermission.CustomerSupportRead | AdminPermission.CustomerSupportOperate | AdminPermission.AuditRead, DateTimeOffset.UtcNow.AddMinutes(-10));
        using var stale = await AdminAsync();
        using var denied = await stale.SendAsync(HttpMethod.Put, "/api/admin/beta/limits", new { maxActiveAccounts = 5, maxStorageBytes = 1_000_000 }, null);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Contains("recent-mfa-required", await denied.Content.ReadAsStringAsync());

        _admin.Session = Session(AdminPermission.CustomerSupportRead | AdminPermission.CustomerSupportOperate | AdminPermission.AuditRead, DateTimeOffset.UtcNow);
        using var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, "/api/admin/beta/limits",
            new { maxActiveAccounts = 26, maxStorageBytes = 15_000_000_000L }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, "/api/admin/beta/limits",
            new { maxActiveAccounts = 25, maxStorageBytes = 15_000_000_001L }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(HttpMethod.Put, "/api/admin/beta/limits",
            new { maxActiveAccounts = 25, maxStorageBytes = 15_000_000_000L }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(HttpMethod.Put, "/api/admin/beta/limits", new { maxActiveAccounts = 1, maxStorageBytes = 5_000_000_000 }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(HttpMethod.Put, "/api/admin/beta/limits", new { maxActiveAccounts = 0, maxStorageBytes = 1 }, null)).StatusCode);
        var code = await CreateLinkInviteAsync(admin);
        await RegisterFullyAsync(code, "ceiling@example.invalid");
        // O teto conta só contas com o email verificado (ADR-0091 adenda (iii)): sem verificação a conta não ocupa vaga.
        using (var unverified = await admin.PostAsync("/api/admin/beta/invites", new { delivery = "link" }, Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Created, unverified.StatusCode);
        await ExecuteAsync("UPDATE accounts SET email_verified=1 WHERE email_normalized=N'CEILING@EXAMPLE.INVALID'");

        using var refused = await admin.PostAsync("/api/admin/beta/invites", new { delivery = "link" }, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("account-ceiling-reached", await refused.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(HttpMethod.Put, "/api/admin/beta/limits", new { maxActiveAccounts = 10, maxStorageBytes = 5_000_000_000 }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync("/api/admin/beta/emergency-stop", new { active = true }, null)).StatusCode);
        using var stopped = await admin.PostAsync("/api/admin/beta/invites", new { delivery = "link" }, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, stopped.StatusCode);
        Assert.Contains("registration-stopped", await stopped.Content.ReadAsStringAsync());
        using var audit = await admin.GetAsync("/api/admin/beta/audit");
        var text = await audit.Content.ReadAsStringAsync();
        Assert.Contains("limits-updated", text);
        Assert.Contains("emergency-stop-set", text);
    }

    [Fact]
    public async Task Resend_replaces_the_pending_invite_and_the_old_code_stops_working()
    {
        using var admin = await AdminAsync();
        var old = await CreateLinkInviteAsync(admin, "reenviar");
        var oldId = await InviteIdAsync(old);

        using var resent = await admin.PostAsync($"/api/admin/beta/invites/{oldId}/resend", new { delivery = "link" }, Guid.NewGuid());
        var link = (await resent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("link").GetString()!;

        Assert.Equal(HttpStatusCode.Created, resent.StatusCode);
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        Assert.Equal(HttpStatusCode.BadRequest, (await BeginAsync(client, "old@example.invalid", old)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await BeginAsync(client, "new@example.invalid", link[(link.IndexOf("invite=", StringComparison.Ordinal) + 7)..])).StatusCode);
        Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM account_invites WHERE revoked_utc IS NOT NULL AND label=N'reenviar'"));
    }

    [Fact]
    public async Task The_admin_boundary_applies_to_every_beta_route()
    {
        _admin.Session = Session(AdminPermission.CustomerSupportRead, DateTimeOffset.UtcNow);
        using var reader = await AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/admin/beta/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync("/api/admin/beta/invites", new { delivery = "link" }, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/admin/beta/audit")).StatusCode);

        _admin.Session = Session(AdminPermission.CustomerSupportOperate, DateTimeOffset.UtcNow);
        using var operate = await AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await operate.PostAsync("/api/admin/beta/invites", new { delivery = "link" }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await operate.PostAsync("/api/admin/beta/invites", new { delivery = "fax" }, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await operate.PostAsync("/api/admin/beta/invites", new { delivery = "email", email = "not-an-email" }, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await operate.PostAsync("/api/admin/beta/invites", new { delivery = "link", label = new string('x', 65) }, Guid.NewGuid())).StatusCode);

        using var anonymous = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        _admin.Session = null;
        foreach (var path in new[] { "/api/admin/beta/summary", "/api/admin/beta/invites", "/api/admin/beta/audit" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);

        _admin.Session = Session(AdminPermission.CustomerSupportOperate, DateTimeOffset.UtcNow);
        using var noCsrf = new HttpRequestMessage(HttpMethod.Post, "/api/admin/beta/emergency-stop") { Content = JsonContent.Create(new { active = true }) };
        noCsrf.Headers.Add("Cookie", "__Host-PocketVault-Admin=" + new string('A', 43));
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.SendAsync(noCsrf)).StatusCode);
        Assert.Equal(0, await CountAsync("SELECT COUNT(*) FROM beta_access_settings WHERE emergency_stop=1"));
    }

    [Fact]
    public async Task The_storage_reconciliation_route_reports_drift_with_a_sanitized_message_and_needs_read_permission()
    {
        await AccountDeletionTestData.SeedRichAccountAsync(_fixture);
        using var admin = await AdminAsync();
        using var inSync = await admin.GetAsync("/api/admin/beta/storage-reconciliation");
        Assert.Equal(HttpStatusCode.OK, inSync.StatusCode);
        Assert.Equal("in-sync", (await inSync.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        await ExecuteAsync("UPDATE dbo.cloud_storage_usage SET used_bytes=0 WHERE singleton=1");
        using var drift = await admin.GetAsync("/api/admin/beta/storage-reconciliation");
        var text = await drift.Content.ReadAsStringAsync();
        var json = JsonDocument.Parse(text).RootElement;
        Assert.Equal("drift", json.GetProperty("status").GetString());
        Assert.True(json.GetProperty("differenceBytes").GetInt64() > 0);
        Assert.Contains("--recount-storage", json.GetProperty("action").GetString());
        Assert.DoesNotContain("RICH-DELETE", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(_logs, line => line.Contains("diverge da soma", StringComparison.Ordinal));

        _admin.Session = Session(AdminPermission.AuditRead, DateTimeOffset.UtcNow);
        using var noRead = await AdminAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await noRead.GetAsync("/api/admin/beta/storage-reconciliation")).StatusCode);
        _admin.Session = null;
        using var anonymous = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/beta/storage-reconciliation")).StatusCode);
    }

    [Fact]
    public async Task The_reconciliation_route_has_a_much_lower_rate_limit_than_the_general_admin_api()
    {
        using var admin = await AdminAsync();
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 8; attempt++)
            using (var response = await admin.GetAsync("/api/admin/beta/storage-reconciliation")) statuses.Add(response.StatusCode);

        Assert.Equal(6, statuses.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(2, statuses.Count(status => status == HttpStatusCode.TooManyRequests));
        using var summary = await admin.GetAsync("/api/admin/beta/summary");
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
    }

    [Fact]
    public async Task Reading_a_customer_needs_a_recent_mfa_and_leaves_a_sanitized_read_record()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture, "SUPPORT-READ@EXAMPLE.INVALID");
        _admin.Session = Session(AdminPermission.CustomerSupportRead, DateTimeOffset.UtcNow.AddMinutes(-10));
        using var stale = await AdminAsync();
        using var denied = await stale.GetAsync($"/api/admin/customers/{account.AccountId}");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Contains("recent-mfa-required", await denied.Content.ReadAsStringAsync());
        Assert.DoesNotContain(_logs, line => line.Contains(account.AccountId.ToString(), StringComparison.OrdinalIgnoreCase));

        _admin.Session = Session(AdminPermission.CustomerSupportRead, DateTimeOffset.UtcNow);
        using var fresh = await AdminAsync();
        using var read = await fresh.GetAsync($"/api/admin/customers/{account.AccountId}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var body = await read.Content.ReadAsStringAsync();
        Assert.DoesNotContain(AccountDeletionTestData.Hash, body, StringComparison.Ordinal);
        Assert.Contains(_logs, line => line.Contains("read customer", StringComparison.Ordinal) && line.Contains(account.AccountId.ToString(), StringComparison.OrdinalIgnoreCase)
            && !line.Contains("EXAMPLE.INVALID", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([(_admin.Session!.AdministratorId, account.AccountId)], _admin.Reads);
    }

    [Fact]
    public async Task A_customer_read_that_cannot_be_audited_is_refused_and_returns_no_data()
    {
        var account = await AccountDeletionTestData.SeedRichAccountAsync(_fixture, "SUPPORT-AUDIT@EXAMPLE.INVALID");
        _admin.Session = Session(AdminPermission.CustomerSupportRead, DateTimeOffset.UtcNow);
        _admin.FailReadAudit = true;
        using var client = await AdminAsync();

        using var refused = await client.GetAsync($"/api/admin/customers/{account.AccountId}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync();
        Assert.Contains("audit-unavailable", body);
        Assert.DoesNotContain("SUPPORT-AUDIT", body, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_admin.Reads);
        Assert.DoesNotContain(_logs, line => line.Contains("read customer", StringComparison.Ordinal));
        Assert.Contains(_logs, line => line.Contains("could not be audited", StringComparison.Ordinal) && !line.Contains("EXAMPLE.INVALID", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class CapturingLoggerProvider(System.Collections.Concurrent.ConcurrentQueue<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Capture(sink);
        public void Dispose() { }

        private sealed class Capture(System.Collections.Concurrent.ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                sink.Enqueue(formatter(state, exception));
        }
    }

    private static AdminSession Session(AdminPermission permissions, DateTimeOffset mfa)
    {
        var now = DateTimeOffset.UtcNow;
        return new(Guid.Parse("11111111-2222-4333-8444-555555555555"), permissions, now, now, now.AddHours(1), mfa);
    }

    private async Task<string> CreateLinkInviteAsync(AdminClient admin, string? label = null)
    {
        using var created = await admin.PostAsync("/api/admin/beta/invites", new { delivery = "link", label }, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var link = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("link").GetString()!;
        return link[(link.IndexOf("invite=", StringComparison.Ordinal) + 7)..];
    }

    private async Task<Guid> InviteIdAsync(string code) =>
        await ScalarGuidAsync($"SELECT invite_id FROM account_invites WHERE code_hash=0x{Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(code)))}");

    private async Task RegisterFullyAsync(string code, string email, HttpClient? client = null)
    {
        var own = client is null;
        client ??= _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        try
        {
            using var started = await BeginAsync(client, email, code);
            Assert.True(started.StatusCode == HttpStatusCode.OK, await started.Content.ReadAsStringAsync());
            var registration = await started.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(Base32.TryDecode(registration.GetProperty("secret").GetString()!, out var secret));
            try
            {
                var token = await AntiforgeryAsync(client);
                using var confirm = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register/confirm")
                {
                    Content = JsonContent.Create(new
                    {
                        registrationId = registration.GetProperty("registrationId").GetGuid(),
                        enrollmentId = registration.GetProperty("enrollmentId").GetGuid(),
                        code = Totp.Compute(secret!, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    })
                };
                confirm.Headers.Add("RequestVerificationToken", token);
                using var confirmed = await client.SendAsync(confirm);
                Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
            }
            finally { CryptographicOperations.ZeroMemory(secret!); }
        }
        finally { if (own) client.Dispose(); }
    }

    private static async Task<string> AntiforgeryAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/antiforgery")).GetProperty("requestToken").GetString()!;

    private static async Task<HttpResponseMessage> BeginAsync(HttpClient client, string email, string code)
    {
        var token = await AntiforgeryAsync(client);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register/begin")
        {
            Content = JsonContent.Create(new { email, password = Password, inviteCode = code, firstName = "Rita", lastName = "Sintética" })
        };
        request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }

    private async Task<AdminClient> AdminAsync()
    {
        _admin.Session ??= Session(AdminPermission.CustomerSupportRead | AdminPermission.CustomerSupportOperate | AdminPermission.AuditRead, DateTimeOffset.UtcNow);
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        using var csrf = await client.GetAsync("/api/admin/auth/antiforgery");
        var token = (await csrf.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestToken").GetString()!;
        var cookie = csrf.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]).Single();
        return new AdminClient(client, $"__Host-PocketVault-Admin={new string('A', 43)}; {cookie}", token);
    }

    private async Task<int> CountAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<Guid> ScalarGuidAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class AdminClient(HttpClient client, string cookie, string token) : IDisposable
    {
        public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null, null);
        public Task<HttpResponseMessage> PostAsync(string path, object body, Guid? idempotency) => SendAsync(HttpMethod.Post, path, body, idempotency);
        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, Guid? idempotency)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Add("Cookie", cookie);
            if (method != HttpMethod.Get) request.Headers.Add("RequestVerificationToken", token);
            if (idempotency is { } key) request.Headers.Add("Idempotency-Key", key.ToString("D"));
            if (body is not null) request.Content = JsonContent.Create(body);
            return client.SendAsync(request);
        }
        public void Dispose() => client.Dispose();
    }

    private sealed class FakeAdminIdentity : IAdminIdentityStore
    {
        public AdminSession? Session { get; set; }
        public Task<string?> LoginAsync(string login, string password, string code, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<AdminSession?> ResolveAsync(string token, CancellationToken ct) => Task.FromResult(Session);
        public Task<bool> StepUpAsync(string token, string password, string code, CancellationToken ct) => Task.FromResult(false);
        public Task RevokeAsync(string token, CancellationToken ct) => Task.CompletedTask;
        public Task RecordHttpDenialAsync(Guid? administratorId, AdminHttpDenialEvent eventType, Guid correlationId, CancellationToken ct) => Task.CompletedTask;
        public List<(Guid Administrator, Guid Account)> Reads { get; } = [];
        public bool FailReadAudit { get; set; }
        public Task RecordCustomerReadAsync(Guid administratorId, Guid accountId, Guid correlationId, CancellationToken ct)
        {
            if (FailReadAudit) throw new AdminIdentityUnavailableException();
            Reads.Add((administratorId, accountId));
            return Task.CompletedTask;
        }
    }
}
