// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Application.Kpi;
using PocketVault.Web.Infrastructure.Kpi;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Indicadores agregados do painel (ADR-0096): serviço, CSV, fronteira HTTP administrativa e leitura SQL. Dados sintéticos.</summary>
public sealed class KpiServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
    private static PlatformKpis Platform() => new(new(5, 4, 1, 2, 25), new(3, 2, 1, 2), new(2, 1, 40), new(1_500_000, 15_000_000_000, 0.01));

    [Fact]
    public async Task Snapshot_always_carries_the_reading_notices_and_validates_the_period()
    {
        var service = new KpiService(new Store(Platform()), new Feedback(), new FixedTimeProvider(Now));

        var snapshot = await service.GetAsync(30, CancellationToken.None);

        Assert.Equal(KpiService.Notices, snapshot.Notices);
        Assert.Contains("submissions-are-not-unique-participants", snapshot.Notices);
        Assert.Contains("voluntary-samples-do-not-represent-the-market", snapshot.Notices);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetAsync(31, CancellationToken.None));
    }

    [Fact]
    public async Task Feedback_outage_does_not_hide_the_platform_indicators()
    {
        var service = new KpiService(new Store(Platform()), new Feedback { Unavailable = true }, new FixedTimeProvider(Now));

        var snapshot = await service.GetAsync(7, CancellationToken.None);

        Assert.Null(snapshot.Feedback);
        Assert.Equal(5, snapshot.Platform.Accounts.Active);
    }

    [Fact]
    public async Task Csv_has_only_aggregates_numbers_stay_numbers_and_formula_prefixes_are_neutralised()
    {
        var feedback = new Feedback { Categories = [new("=HYPERLINK(\"x\")", 2), new("problem", 3)], Index = -40 };
        var snapshot = await new KpiService(new Store(Platform()), feedback, new FixedTimeProvider(Now)).GetAsync(30, CancellationToken.None);

        var csv = KpiService.ToCsv(snapshot);

        Assert.StartsWith("section,metric,value,periodDays,generatedUtc\r\n", csv);
        Assert.Contains("\"accounts\",\"active\",5,30,", csv);
        Assert.Contains("\"feedback\",\"recommendation-index\",-40,30,", csv);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", csv);
        Assert.DoesNotContain("\n=", csv);
        Assert.Contains("\"notice\",\"desktop-installations-without-account-are-not-visible\",\"\"", csv);
        foreach (var forbidden in new[] { "email", "name,", "comment", "token", "password" })
            Assert.DoesNotContain(forbidden, csv.Split("\r\n")[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_contracts_expose_no_personal_or_vault_fields()
    {
        var names = typeof(PlatformKpis).Assembly.GetTypes().Where(t => t.Namespace == "PocketVault.Web.Application.Kpi")
            .SelectMany(t => t.GetProperties()).Select(p => p.Name).ToArray();
        Assert.NotEmpty(names);
        Assert.DoesNotContain(names, name => System.Text.RegularExpressions.Regex.IsMatch(name, "(?i)^(email|token|comment|envelope|password|vaultid|deviceid|devicename|ipaddress|displayname)$"));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private sealed class Store(PlatformKpis value) : IKpiStore { public Task<PlatformKpis> ReadAsync(int days, DateTimeOffset now, CancellationToken ct) => Task.FromResult(value); }
    private sealed class Feedback : IFeedbackStore
    {
        internal bool Unavailable { get; init; }
        internal IReadOnlyList<CountMetric> Categories { get; init; } = [];
        internal double? Index { get; init; }
        public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) =>
            Unavailable ? Task.FromException<FeedbackStatistics>(new FeedbackUnavailableException())
                : Task.FromResult(new FeedbackStatistics(days, 6, 5, 4.2, 1, 2, 0, 8, [], Categories, [], [], [], [], 12, Index, [], NumberOfEvaluations: 5));
        public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) => throw new NotSupportedException();
        public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
    }
}

public sealed class KpiHttpSecurityTests
{
    private const string Cookie = "__Host-PocketVault-Admin=";

    [Fact]
    public async Task Anonymous_callers_and_desktop_or_extension_bearers_are_never_administrators()
    {
        await using var factory = Factory(new Identity());
        using var client = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/kpis")).StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/kpis");
        request.Headers.Add("Authorization", "Bearer " + new string('A', 43));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);
        using var export = new HttpRequestMessage(HttpMethod.Get, "/api/admin/kpis/export");
        export.Headers.Add("Authorization", "Bearer " + new string('A', 43));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(export)).StatusCode);
    }

    [Fact]
    public async Task Reading_needs_customer_support_read_and_a_valid_period_and_is_never_cached()
    {
        var admin = new Identity();
        await using var factory = Factory(admin);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("Cookie", Cookie + new string('A', 43));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/kpis")).StatusCode);
        admin.Permissions = AdminPermission.AdminRead | AdminPermission.CommercialPublish;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/kpis")).StatusCode);
        admin.Permissions = AdminPermission.CustomerSupportRead;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/kpis?days=31")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/admin/kpis?days=-1")).StatusCode);

        using var response = await client.GetAsync("/api/admin/kpis?days=90");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(90, json.RootElement.GetProperty("days").GetInt32());
        Assert.Equal(5, json.RootElement.GetProperty("accounts").GetProperty("active").GetInt32());
        Assert.Equal(4, json.RootElement.GetProperty("notices").GetArrayLength());
        var raw = json.RootElement.GetRawText();
        foreach (var forbidden in new[] { "email", "token", "password", "vaultId", "accountId", "deviceName" })
            Assert.DoesNotContain(forbidden, raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Export_needs_recent_mfa_and_returns_a_bom_csv()
    {
        var admin = new Identity { Permissions = AdminPermission.CustomerSupportRead, RecentMfa = false };
        await using var factory = Factory(admin);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("Cookie", Cookie + new string('A', 43));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/kpis/export")).StatusCode);
        admin.RecentMfa = true;

        using var response = await client.GetAsync("/api/admin/kpis/export?days=7");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.StartsWith("section,metric,value,periodDays,generatedUtc", Encoding.UTF8.GetString(bytes[3..]));
    }

    [Fact]
    public async Task An_unavailable_source_returns_a_generic_503()
    {
        var admin = new Identity { Permissions = AdminPermission.CustomerSupportRead };
        await using var factory = Factory(admin, unavailable: true);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("Cookie", Cookie + new string('A', 43));
        using var response = await client.GetAsync("/api/admin/kpis");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("Sql", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = false });
    private static WebApplicationFactory<Program> Factory(Identity admin, bool unavailable = false) => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        IsolatedWebTestHost.Configure(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAdminIdentityStore>(); services.AddSingleton<IAdminIdentityStore>(admin);
            services.RemoveAll<IKpiStore>();
            if (unavailable) services.AddSingleton<IKpiStore>(new UnavailableKpiStore());
            else services.AddSingleton<IKpiStore>(new FakeStore());
            services.RemoveAll<IFeedbackStore>(); services.AddSingleton<IFeedbackStore>(new FakeFeedback());
        });
    });

    private sealed class FakeStore : IKpiStore
    {
        public Task<PlatformKpis> ReadAsync(int days, DateTimeOffset now, CancellationToken ct) =>
            Task.FromResult(new PlatformKpis(new(5, 4, 1, 2, 25), new(3, 2, 1, 2), new(2, 1, 40), new(1_500_000, 15_000_000_000, 0.01)));
    }
    private sealed class FakeFeedback : IFeedbackStore
    {
        public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) =>
            Task.FromResult(new FeedbackStatistics(days, 0, 0, null, 0, 0, 0, 0, [], [], [], [], [], [], 0, null, []));
        public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) => Task.CompletedTask;
        public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => Task.FromResult(new FeedbackPage([], 0));
        public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult<FeedbackEntry?>(null);
        public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct) => Task.FromResult(true);
        public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PublicTestimonial>>([]);
        public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct) => Task.FromResult(0);
    }
    private sealed class Identity : IAdminIdentityStore
    {
        internal AdminPermission Permissions { get; set; } = 0;
        internal bool RecentMfa { get; set; } = true;
        public Task<AdminSession?> ResolveAsync(string token, CancellationToken ct) => Task.FromResult<AdminSession?>(new(Guid.NewGuid(), Permissions, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1),
            DateTimeOffset.UtcNow.AddMinutes(RecentMfa ? 0 : -10)));
        public Task RecordHttpDenialAsync(Guid? administratorId, AdminHttpDenialEvent eventType, Guid correlationId, CancellationToken ct) => Task.CompletedTask;
        public Task RecordCustomerReadAsync(Guid administratorId, Guid accountId, Guid correlationId, CancellationToken ct) => Task.CompletedTask;
        public Task<string?> LoginAsync(string login, string password, string code, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> StepUpAsync(string token, string password, string code, CancellationToken ct) => throw new NotSupportedException();
        public Task RevokeAsync(string token, CancellationToken ct) => Task.CompletedTask;
    }
}

/// <summary>Leitura SQL real (LocalDB descartável) com dados sintéticos: confirma datas, estados e que nada sai fora dos agregados.</summary>
public sealed class SqlServerKpiStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
    private SqlServerKpiStore _store = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        var provider = new SqlServerConnectionProvider(_fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();
        _store = new(provider);
    }
    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task An_empty_database_gives_zeros_the_ceilings_and_no_invented_percentages()
    {
        var kpis = await _store.ReadAsync(30, Now, CancellationToken.None);

        Assert.Equal(new AccountKpis(0, 0, 0, 0, kpis.Accounts.Ceiling), kpis.Accounts);
        Assert.NotNull(kpis.Accounts.Ceiling);
        Assert.Equal(new DesktopKpis(0, 0, 0, 0), kpis.Desktop);
        Assert.Equal(new SyncKpis(0, 0, 0), kpis.Sync);
        Assert.Equal(0, kpis.Storage.UsedBytes);
        Assert.Equal(0d, kpis.Storage.UsedPercent);
    }

    [Fact]
    public async Task Counts_follow_account_state_verification_activations_and_the_period()
    {
        var a1 = Guid.NewGuid(); var a2 = Guid.NewGuid(); var a3 = Guid.NewGuid(); var deleted = Guid.NewGuid();
        var v1 = Guid.NewGuid(); var v2 = Guid.NewGuid();
        var recent = Now.AddDays(-2); var old = Now.AddDays(-60);
        await Execute($"""
            INSERT INTO dbo.accounts(account_id,display_name,status,email_verified,created_utc) VALUES
              ('{a1}',N'Synthetic 1',1,1,'{recent:O}'), ('{a2}',N'Synthetic 2',1,0,'{old:O}'), ('{a3}',N'Synthetic 3',1,1,'{old:O}');
            INSERT INTO dbo.accounts(account_id,display_name,status,email_verified,deleted_utc,created_utc) VALUES ('{deleted}',N'Synthetic gone',2,1,'{recent:O}','{recent:O}');
            INSERT INTO dbo.vaults(vault_id) VALUES ('{v1}'),('{v2}');
            INSERT INTO dbo.desktop_account_devices(account_id,device_id,device_name,token_hash,created_utc,expires_utc,revoked_utc) VALUES
              ('{a1}','{Guid.NewGuid()}',N'Synthetic PC',{Hash(1)},'{recent:O}','{Now.AddDays(30):O}',NULL),
              ('{a1}','{Guid.NewGuid()}',N'Synthetic PC 2',{Hash(2)},'{old:O}','{Now.AddDays(30):O}',NULL),
              ('{a3}','{Guid.NewGuid()}',N'Synthetic revoked',{Hash(3)},'{old:O}','{Now.AddDays(30):O}','{recent:O}'),
              ('{a3}','{Guid.NewGuid()}',N'Synthetic expired',{Hash(4)},'{old:O}','{Now.AddDays(-1):O}',NULL);
            INSERT INTO dbo.encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc) VALUES
              ('{v1}',1,'{Guid.NewGuid()}',1,0x0102,0,'{recent:O}'), ('{v1}',2,'{Guid.NewGuid()}',1,0x0102,0,'{recent:O}'),
              ('{v2}',1,'{Guid.NewGuid()}',1,0x0102,0,'{old:O}'), ('{v2}',3,'{Guid.NewGuid()}',2,NULL,1,'{old:O}');
            UPDATE dbo.cloud_storage_usage SET used_bytes=1500000000 WHERE singleton=1;
            """);

        var kpis = await _store.ReadAsync(30, Now, CancellationToken.None);

        Assert.Equal(3, kpis.Accounts.Active);
        Assert.Equal(2, kpis.Accounts.Verified);
        Assert.Equal(1, kpis.Accounts.Unverified);
        Assert.Equal(1, kpis.Accounts.CreatedInPeriod);
        Assert.Equal(2, kpis.Desktop.ActiveActivations);
        Assert.Equal(1, kpis.Desktop.AccountsWithActivation);
        Assert.Equal(1, kpis.Desktop.ActivatedInPeriod);
        Assert.Equal(2, kpis.Sync.VaultsWithEncryptedData);
        Assert.Equal(1, kpis.Sync.VaultsWrittenInPeriod);
        Assert.Equal(2, kpis.Sync.RecordsChangedInPeriod);
        Assert.Equal(1_500_000_000, kpis.Storage.UsedBytes);
        Assert.Equal(10d, kpis.Storage.UsedPercent);   // teto de 15 GB do beta académico
        Assert.Equal(3, (await _store.ReadAsync(90, Now, CancellationToken.None)).Accounts.Active);
        Assert.Equal(4, (await _store.ReadAsync(90, Now, CancellationToken.None)).Sync.RecordsChangedInPeriod);
    }

    [Fact]
    public void The_store_is_read_only_and_touches_only_tables_the_runtime_role_can_already_select()
    {
        var statements = typeof(SqlServerKpiStore).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToArray();
        Assert.NotEmpty(statements);
        var granted = SqlServerRuntimeGrantMatrix.TablePermissions;
        foreach (var sql in statements)
        {
            Assert.DoesNotMatch(@"(?i)\b(INSERT|UPDATE|DELETE|MERGE|EXEC|DROP|ALTER|CREATE|TRUNCATE)\b", sql);
            foreach (System.Text.RegularExpressions.Match table in System.Text.RegularExpressions.Regex.Matches(sql, @"dbo\.(\w+)"))
                Assert.Contains((table.Groups[1].Value, "SELECT"), granted);
            // Nenhuma coluna de conteúdo é lida.
            Assert.DoesNotMatch(@"(?i)\b(envelope|email_normalized|password_hash|display_name|device_name|token_hash)\b", sql);
        }
    }

    [Fact]
    public async Task An_unreachable_or_misconfigured_source_is_reported_without_leaking_connection_details()
    {
        var broken = new SqlServerKpiStore(new SqlServerConnectionProvider("Server=(localdb)\\pocketvault-missing-synthetic;Database=x;Integrated Security=true;Connect Timeout=1"));

        var error = await Assert.ThrowsAsync<KpiUnavailableException>(() => broken.ReadAsync(7, Now, CancellationToken.None));

        Assert.DoesNotContain("localdb", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static string Hash(int seed) => "0x" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("synthetic" + seed.ToString(CultureInfo.InvariantCulture))));

    private async Task Execute(string sql)
    {
        await using var connection = new SqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
