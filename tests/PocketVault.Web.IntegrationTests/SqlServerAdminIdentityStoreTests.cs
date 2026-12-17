// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Administration;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerAdminIdentityStoreTests : IAsyncLifetime
{
    private const string Password = "SyntheticLongAdminPassword!123";
    private readonly SqlServerDisposableFixture fixture = new();
    private readonly SyntheticProtector protector = new();
    private readonly byte[] secret = RandomNumberGenerator.GetBytes(24);
    private readonly MovableClock clock = new(DateTimeOffset.Parse("2026-10-19T12:00:00Z"));
    private SqlServerConnectionProvider provider = null!;

    public async Task InitializeAsync()
    {
        await fixture.InitializeAsync();
        provider = new SqlServerConnectionProvider(fixture.ConnectionString);
        await new SqlServerAuthSchemaMigrator(provider).MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        CryptographicOperations.ZeroMemory(secret);
        await fixture.DisposeAsync();
    }

    [Fact]
    public async Task Sql_server_operator_provisioning_login_replay_and_revocation_work()
    {
        var store = Store();
        var administratorId = await ProvisionAsync("admin_sql", AdminPermission.AdminRead | AdminPermission.CommercialPublish);

        clock.Advance(TimeSpan.FromSeconds(30));
        var loginCode = Code();
        var token = await store.LoginAsync("admin_sql", Password, loginCode, default);
        Assert.NotNull(token);
        Assert.Null(await store.LoginAsync("admin_sql", Password, loginCode, default));
        var session = await store.ResolveAsync(token!, default);
        Assert.Equal(administratorId, session?.AdministratorId);
        Assert.True(session?.HasPermission(AdminPermission.CommercialPublish));

        await store.RevokeAsync(token!, default);
        Assert.Null(await store.ResolveAsync(token!, default));

        var provisioned = (await AuditAsync(administratorId, "provisioned")).Single();
        Assert.Equal(32, provisioned.OperatorHash!.Length);
        Assert.Equal(32, provisioned.ReasonHash!.Length);
    }

    [Fact]
    public async Task A_customer_read_is_recorded_append_only_with_ids_and_a_missing_administrator_is_refused()
    {
        var store = Store();
        var administratorId = await ProvisionAsync("admin_reader", AdminPermission.CustomerSupportRead);
        var account = Guid.NewGuid();
        var correlation = Guid.NewGuid();

        await store.RecordCustomerReadAsync(administratorId, account, correlation, default);

        var row = Assert.Single(await AuditAsync(administratorId, "customer_read:" + account.ToString("N")));
        await using (var db = Context())
        {
            var stored = await db.Audit.SingleAsync(x => x.EventType == "customer_read:" + account.ToString("N"));
            Assert.Equal(correlation, stored.CorrelationId);
            Assert.Equal(administratorId, stored.AdministratorId);
        }
        Assert.NotNull(row);
        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => store.RecordCustomerReadAsync(Guid.NewGuid(), account, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.RecordCustomerReadAsync(administratorId, Guid.Empty, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Unknown_logins_are_refused_and_audited_without_an_administrator()
    {
        await ProvisionAsync("admin_known");
        clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Null(await Store().LoginAsync("nobody_here", Password, Code(), default));

        await using var db = Context();
        var audit = await db.Audit.Where(x => x.AdministratorId == null).ToListAsync();
        Assert.Single(audit);
        Assert.Equal("login_failed", audit[0].EventType);
    }

    [Fact]
    public async Task Five_failures_lock_the_account_until_the_lock_expires_and_a_success_resets_it()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_lock");
        clock.Advance(TimeSpan.FromSeconds(30));

        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Null(await store.LoginAsync("admin_lock", "WrongSyntheticPassword!987", Code(), default));
        var locked = await PrincipalAsync(id);
        Assert.Equal(5, locked.FailedAttempts);
        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(15), locked.LockedUntilUtc);

        Assert.Null(await store.LoginAsync("admin_lock", Password, Code(), default));
        Assert.Single(await AuditAsync(id, "login_locked"));

        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.NotNull(await store.LoginAsync("admin_lock", Password, Code(), default));
        var recovered = await PrincipalAsync(id);
        Assert.Equal(0, recovered.FailedAttempts);
        Assert.Null(recovered.LockedUntilUtc);
    }

    [Fact]
    public async Task A_wrong_code_counts_as_a_failure_and_never_advances_the_stored_step()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_code");
        var before = (await PrincipalAsync(id)).LastTotpStep;
        clock.Advance(TimeSpan.FromSeconds(30));
        var farFuture = Totp.Compute(secret, clock.GetUtcNow().ToUnixTimeSeconds() + 3600);

        Assert.Null(await store.LoginAsync("admin_code", Password, farFuture, default));

        var afterFailure = await PrincipalAsync(id);
        Assert.Equal(1, afterFailure.FailedAttempts);
        Assert.Equal(before, afterFailure.LastTotpStep);
        Assert.NotNull(await store.LoginAsync("admin_code", Password, Code(), default));
        var afterSuccess = await PrincipalAsync(id);
        Assert.Equal(0, afterSuccess.FailedAttempts);
        Assert.True(afterSuccess.LastTotpStep > before);
    }

    [Fact]
    public async Task Concurrent_logins_with_one_code_create_exactly_one_session()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_race");
        clock.Advance(TimeSpan.FromSeconds(30));
        var code = Code();

        var tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.LoginAsync("admin_race", Password, code, default)));

        Assert.Single(tokens, token => token is not null);
        await using var db = Context();
        Assert.Equal(1, await db.Sessions.CountAsync(x => x.AdministratorId == id));
    }

    [Fact]
    public async Task Sessions_expire_when_idle_or_after_the_absolute_lifetime_and_malformed_tokens_are_refused()
    {
        var store = Store();
        await ProvisionAsync("admin_expiry", AdminPermission.AdminRead);
        clock.Advance(TimeSpan.FromSeconds(30));
        var idle = await store.LoginAsync("admin_expiry", Password, Code(), default);
        Assert.NotNull(await store.ResolveAsync(idle!, default));
        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.NotNull(await store.ResolveAsync(idle!, default));
        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Null(await store.ResolveAsync(idle!, default));

        clock.Advance(TimeSpan.FromSeconds(30));
        var long_ = await store.LoginAsync("admin_expiry", Password, Code(), default);
        for (var index = 0; index < 34; index++)
        {
            clock.Advance(TimeSpan.FromMinutes(14));
            Assert.NotNull(await store.ResolveAsync(long_!, default));
        }
        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Null(await store.ResolveAsync(long_!, default));

        Assert.Null(await store.ResolveAsync("short", default));
        Assert.Null(await store.ResolveAsync(new string('+', 43), default));
        Assert.Null(await store.ResolveAsync(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_'), default));
    }

    [Fact]
    public async Task Resolving_a_session_moves_the_last_seen_time_and_revocation_is_audited_once()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_seen", AdminPermission.AdminRead);
        clock.Advance(TimeSpan.FromSeconds(30));
        var token = (await store.LoginAsync("admin_seen", Password, Code(), default))!;
        clock.Advance(TimeSpan.FromMinutes(5));

        var session = await store.ResolveAsync(token, default);

        Assert.NotNull(session);
        Assert.Equal(clock.GetUtcNow(), session.LastSeenUtc);
        await store.RevokeAsync(token, default);
        await store.RevokeAsync(token, default);
        await store.RevokeAsync("not-a-token", default);
        Assert.Single(await AuditAsync(id, "session_revoked"));
    }

    [Fact]
    public async Task Step_up_requires_a_fresh_code_and_the_password_of_the_session_owner()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_step");
        clock.Advance(TimeSpan.FromSeconds(30));
        var token = (await store.LoginAsync("admin_step", Password, Code(), default))!;
        clock.Advance(TimeSpan.FromSeconds(60));
        var fresh = Code();

        Assert.False(await store.StepUpAsync(token, "WrongSyntheticPassword!987", fresh, default));
        Assert.True(await store.StepUpAsync(token, Password, fresh, default));
        Assert.Equal(clock.GetUtcNow(), (await SessionsAsync(id)).Single().MfaUtc);
        Assert.False(await store.StepUpAsync(token, Password, fresh, default));
        Assert.False(await store.StepUpAsync("short", Password, fresh, default));
        Assert.Single(await AuditAsync(id, "step_up_success"));

        await store.RevokeAsync(token, default);
        clock.Advance(TimeSpan.FromSeconds(60));
        Assert.False(await store.StepUpAsync(token, Password, Code(), default));
    }

    [Fact]
    public async Task Revoking_all_sessions_is_audited_with_hashes_and_ignores_unknown_administrators()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_all", AdminPermission.AdminRead);
        clock.Advance(TimeSpan.FromSeconds(30));
        var first = (await store.LoginAsync("admin_all", Password, Code(), default))!;
        clock.Advance(TimeSpan.FromSeconds(30));
        var second = (await store.LoginAsync("admin_all", Password, Code(), default))!;

        await store.RevokeAllAsync(id, "synthetic-operator", "synthetic reason", default);
        await store.RevokeAllAsync(Guid.NewGuid(), "synthetic-operator", "synthetic reason", default);

        Assert.Null(await store.ResolveAsync(first, default));
        Assert.Null(await store.ResolveAsync(second, default));
        var audit = (await AuditAsync(id, "all_sessions_revoked")).Single();
        Assert.Equal(32, audit.OperatorHash!.Length);
        Assert.Equal(32, audit.ReasonHash!.Length);
        await Assert.ThrowsAsync<ArgumentException>(() => store.RevokeAllAsync(id, "", "reason", default));
        await Assert.ThrowsAsync<ArgumentException>(() => store.RevokeAllAsync(id, "operator", new string('x', 1025), default));
    }

    [Fact]
    public async Task Http_denials_are_recorded_with_their_correlation()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_deny");
        var correlation = Guid.NewGuid();

        await store.RecordHttpDenialAsync(id, AdminHttpDenialEvent.PermissionDenied, correlation, default);
        await store.RecordHttpDenialAsync(null, AdminHttpDenialEvent.RateLimited, Guid.NewGuid(), default);
        await store.RecordHttpDenialAsync(id, AdminHttpDenialEvent.CsrfRejected, Guid.NewGuid(), default);

        await using var db = Context();
        var stored = await db.Audit.SingleAsync(x => x.CorrelationId == correlation);
        Assert.Equal(id, stored.AdministratorId);
        Assert.Equal(AdminHttpDenialEvent.PermissionDenied.ToPersistedName(), stored.EventType);
        Assert.Equal(1, await db.Audit.CountAsync(x => x.AdministratorId == null && x.EventType == AdminHttpDenialEvent.RateLimited.ToPersistedName()));
        await Assert.ThrowsAsync<ArgumentException>(() => store.RecordHttpDenialAsync(id, AdminHttpDenialEvent.RateLimited, Guid.Empty, default));
    }

    [Fact]
    public async Task Unavailable_storage_is_reported_as_a_sanitized_identity_failure()
    {
        var missing = new SqlServerConnectionProvider(new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = "PocketVaultMissingSynthetic_" + Guid.NewGuid().ToString("N"), ConnectRetryCount = 0, ConnectTimeout = 1
        }.ConnectionString);
        var store = new SqlServerAdminIdentityStore(missing, protector, clock);
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => store.LoginAsync("admin_sql", Password, "123456", default));
        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => store.ResolveAsync(token, default));
        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => store.StepUpAsync(token, Password, "123456", default));
        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => store.RevokeAsync(token, default));
        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => store.RevokeAllAsync(Guid.NewGuid(), "operator", "reason", default));
        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => new AdminOperatorProvisioner(missing, protector, clock)
            .CreateAsync("admin_down", Password, secret, Code(), AdminPermission.AdminRead, "operator", "reason", default));
        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() =>
            store.RecordHttpDenialAsync(null, AdminHttpDenialEvent.RateLimited, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task Provisioning_refuses_duplicates_weak_factors_and_incomplete_permissions()
    {
        var provisioner = Provisioner();
        await ProvisionAsync("admin_dup");
        var code = Code();

        await Assert.ThrowsAsync<AdminIdentityUnavailableException>(() => provisioner.CreateAsync("ADMIN_DUP", Password, secret, code, AdminPermission.AdminRead, "operator", "reason", default));
        await Assert.ThrowsAsync<ArgumentException>(() => provisioner.CreateAsync("ab", Password, secret, code, AdminPermission.AdminRead, "operator", "reason", default));
        await Assert.ThrowsAsync<ArgumentException>(() => provisioner.CreateAsync("admin_weak", "short", secret, code, AdminPermission.AdminRead, "operator", "reason", default));
        await Assert.ThrowsAsync<ArgumentException>(() => provisioner.CreateAsync("admin_weak", Password, secret, "000000", AdminPermission.AdminRead, "operator", "reason", default));
        await Assert.ThrowsAsync<ArgumentException>(() => provisioner.CreateAsync("admin_weak", Password, secret, code, 0, "operator", "reason", default));
        await using var db = Context();
        Assert.Equal(1, await db.Principals.CountAsync());
    }

    [Fact]
    public async Task Resetting_factors_replaces_credentials_clears_the_lock_and_revokes_sessions()
    {
        var store = Store();
        var id = await ProvisionAsync("admin_reset", AdminPermission.AdminRead);
        clock.Advance(TimeSpan.FromSeconds(30));
        var oldToken = (await store.LoginAsync("admin_reset", Password, Code(), default))!;
        for (var attempt = 0; attempt < 5; attempt++)
            await store.LoginAsync("admin_reset", "WrongSyntheticPassword!987", Code(), default);
        Assert.NotNull((await PrincipalAsync(id)).LockedUntilUtc);

        var newSecret = RandomNumberGenerator.GetBytes(24);
        const string newPassword = "AnotherSyntheticAdminPassword!456";
        Assert.True(await Provisioner().ResetFactorsAsync(id, newPassword, newSecret,
            Totp.Compute(newSecret, clock.GetUtcNow().ToUnixTimeSeconds()), "synthetic-operator", "synthetic reset", default));
        Assert.False(await Provisioner().ResetFactorsAsync(Guid.NewGuid(), newPassword, newSecret,
            Totp.Compute(newSecret, clock.GetUtcNow().ToUnixTimeSeconds()), "synthetic-operator", "synthetic reset", default));

        var principal = await PrincipalAsync(id);
        Assert.Equal(0, principal.FailedAttempts);
        Assert.Null(principal.LockedUntilUtc);
        Assert.Null(await store.ResolveAsync(oldToken, default));
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(await store.LoginAsync("admin_reset", Password, Code(), default));
        Assert.NotNull(await store.LoginAsync("admin_reset", newPassword,
            Totp.Compute(newSecret, clock.GetUtcNow().ToUnixTimeSeconds()), default));
        Assert.Single(await AuditAsync(id, "factors_reset_sessions_revoked"));
    }

    [Fact]
    public async Task Concurrent_step_ups_with_one_code_succeed_exactly_once()
    {
        var store = Store();
        await ProvisionAsync("admin_step_race");
        clock.Advance(TimeSpan.FromSeconds(30));
        var token = (await store.LoginAsync("admin_step_race", Password, Code(), default))!;
        clock.Advance(TimeSpan.FromSeconds(60));
        var fresh = Code();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.StepUpAsync(token, Password, fresh, default)));

        Assert.Single(results, success => success);
    }

    [Fact]
    public async Task Accepting_a_step_only_advances_the_counter_and_reports_one_row()
    {
        var id = await ProvisionAsync("admin_step_guard");
        await using var db = Context();
        var provisioned = (await PrincipalAsync(id)).LastTotpStep;
        var advanced = provisioned + 10;

        Assert.Equal(1, await SqlServerAdminIdentityStore.AcceptStepAsync(db, id, advanced, clock.GetUtcNow(), default));
        // Defesa em profundidade: um passo igual ou anterior nunca recua nem repete o contador.
        Assert.Equal(0, await SqlServerAdminIdentityStore.AcceptStepAsync(db, id, advanced, clock.GetUtcNow(), default));
        Assert.Equal(0, await SqlServerAdminIdentityStore.AcceptStepAsync(db, id, advanced - 5, clock.GetUtcNow(), default));
        Assert.Equal(advanced, (await PrincipalAsync(id)).LastTotpStep);
    }

    [Fact]
    public async Task Login_refuses_a_code_whose_step_was_accepted_concurrently_and_creates_no_session()
    {
        var id = await ProvisionAsync("admin_login_step_race");
        clock.Advance(TimeSpan.FromSeconds(30));
        var store = Store();
        var code = Code();
        var interceptor = new AdvanceStepBeforeAcceptInterceptor(@"last_totp_step\]\s*=\s*@", "UPDATE dbo.admin_principals SET last_totp_step=last_totp_step+1000000;");
        store.ConfigureContext = options => options.AddInterceptors(interceptor);

        Assert.Null(await store.LoginAsync("admin_login_step_race", Password, code, default));

        Assert.True(interceptor.Fired);
        await using var db = Context();
        Assert.Equal(0, await db.Sessions.CountAsync(x => x.AdministratorId == id));
        // A transação foi revertida: o contador não ficou avançado e o mesmo código ainda vale.
        store.ConfigureContext = null;
        Assert.NotNull(await store.LoginAsync("admin_login_step_race", Password, code, default));
    }

    [Fact]
    public async Task Step_up_refuses_a_code_whose_step_was_accepted_concurrently()
    {
        await ProvisionAsync("admin_stepup_step_race");
        clock.Advance(TimeSpan.FromSeconds(30));
        var store = Store();
        var token = (await store.LoginAsync("admin_stepup_step_race", Password, Code(), default))!;
        clock.Advance(TimeSpan.FromSeconds(60));
        var fresh = Code();
        var interceptor = new AdvanceStepBeforeAcceptInterceptor(@"last_totp_step\]\s*=\s*@", "UPDATE dbo.admin_principals SET last_totp_step=last_totp_step+1000000;");
        store.ConfigureContext = options => options.AddInterceptors(interceptor);

        Assert.False(await store.StepUpAsync(token, Password, fresh, default));

        Assert.True(interceptor.Fired);
        store.ConfigureContext = null;
        Assert.True(await store.StepUpAsync(token, Password, fresh, default));
    }

    private SqlServerAdminIdentityStore Store() => new(provider, protector, clock);

    private AdminOperatorProvisioner Provisioner() => new(provider, protector, clock);

    private string Code() => Totp.Compute(secret, clock.GetUtcNow().ToUnixTimeSeconds());

    private Task<Guid> ProvisionAsync(string login, AdminPermission permissions = AdminPermission.AdminRead) =>
        Provisioner().CreateAsync(login, Password, secret, Code(), permissions, "synthetic-operator", "synthetic SQL test", default);

    private AdminDbContext Context() => new(new DbContextOptionsBuilder<AdminDbContext>()
        .UseSqlServer(fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    private async Task<AdminPrincipalRow> PrincipalAsync(Guid id)
    {
        await using var db = Context();
        return await db.Principals.SingleAsync(x => x.AdministratorId == id);
    }

    private async Task<List<AdminSessionRow>> SessionsAsync(Guid id)
    {
        await using var db = Context();
        return await db.Sessions.Where(x => x.AdministratorId == id).ToListAsync();
    }

    private async Task<List<AdminAuditRow>> AuditAsync(Guid id, string eventType)
    {
        await using var db = Context();
        return await db.Audit.Where(x => x.AdministratorId == id && x.EventType == eventType).ToListAsync();
    }

    private sealed class SyntheticProtector : IAdminTotpSecretProtector
    {
        public byte[] Protect(ReadOnlySpan<byte> value) => value.ToArray();
        public byte[]? Unprotect(byte[] value) => value.ToArray();
    }

    private sealed class MovableClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan value) => current += value;
    }
}
