// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Infrastructure.Administration;
using PocketVault.Web.Infrastructure.Feedback;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// A administração, o catálogo comercial e o feedback usam a mesma ligação PocketVaultAuth do runtime: com o papel
/// de privilégio mínimo (script real) têm de funcionar, e as auditorias continuam só de acrescentar.
/// </summary>
public sealed class SqlServerRuntimeAdminFeedbackTests : IAsyncLifetime
{
    private const string Password = "SyntheticLongAdminPassword!123";
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly SqlServerDisposableFixture _empty = new();
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(24);
    private readonly Clock _clock = new(DateTimeOffset.UtcNow);
    private SqlServerRuntimePrincipal _runtime = null!;
    private string _runtimeConnection = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _empty.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _runtime = await SqlServerRuntimePrincipal.CreateAsync(_fixture, _empty);
        await _runtime.GrantCombinedRuntimePermissionsAsync();
        _runtimeConnection = _runtime.ForDatabase(_fixture);
    }

    public async Task DisposeAsync()
    {
        CryptographicOperations.ZeroMemory(_secret);
        await _runtime.DisposeAsync();
        await _empty.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task The_admin_login_step_up_revocation_and_denial_audit_work_with_the_minimal_role()
    {
        var owner = new SqlServerConnectionProvider(_fixture.ConnectionString);
        var protector = new Protector();
        var administratorId = await new AdminOperatorProvisioner(owner, protector, _clock).CreateAsync("admin_runtime", Password, _secret,
            Code(), AdminPermission.AdminRead, "synthetic-operator", "synthetic runtime grant test", default);
        var store = new SqlServerAdminIdentityStore(new SqlServerConnectionProvider(_runtimeConnection), protector, _clock);

        _clock.Advance(TimeSpan.FromSeconds(60));
        var token = Assert.IsType<string>(await store.LoginAsync("admin_runtime", Password, Code(), default));
        Assert.Equal(administratorId, (await store.ResolveAsync(token, default))?.AdministratorId);
        _clock.Advance(TimeSpan.FromSeconds(60));
        Assert.True(await store.StepUpAsync(token, Password, Code(), default));
        Assert.Null(await store.LoginAsync("admin_runtime", "WrongSyntheticPassword!987", Code(), default));
        await store.RecordHttpDenialAsync(administratorId, AdminHttpDenialEvent.PermissionDenied, Guid.NewGuid(), default);
        await store.RevokeAsync(token, default);
        Assert.Null(await store.ResolveAsync(token, default));
        await store.RevokeAllAsync(administratorId, "synthetic-operator", "synthetic reason", default);

        foreach (var eventType in new[] { "login_success", "step_up_success", "login_failed", "permission_denied", "session_revoked", "all_sessions_revoked" })
            Assert.True(await CountAsync("SELECT COUNT(*) FROM dbo.admin_auth_audit WHERE event_type=@e", ("@e", eventType)) >= 1, eventType);
    }

    [Fact]
    public async Task The_aggregate_kpis_are_read_with_the_minimal_role_and_the_role_cannot_write_what_they_read()
    {
        var store = new PocketVault.Web.Infrastructure.Kpi.SqlServerKpiStore(new SqlServerConnectionProvider(_runtimeConnection));

        var kpis = await store.ReadAsync(30, DateTimeOffset.UtcNow, default);

        Assert.Equal(0, kpis.Accounts.Active);
        Assert.NotNull(kpis.Storage.CeilingBytes);
        // Só leitura: o papel não ganhou nada para os KPIs (sem UPDATE em accounts, sem INSERT em tabelas de leitura).
        await using var connection = new SqlConnection(_runtimeConnection);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT HAS_PERMS_BY_NAME(N'dbo.accounts',N'OBJECT',N'UPDATE'), HAS_PERMS_BY_NAME(N'dbo.cloud_storage_usage',N'OBJECT',N'UPDATE'), HAS_PERMS_BY_NAME(N'dbo.beta_access_settings',N'OBJECT',N'INSERT')", connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt32(0));
        Assert.Equal(0, reader.GetInt32(1));
        Assert.Equal(0, reader.GetInt32(2));
    }

    [Fact]
    public async Task Feedback_submission_moderation_withdrawal_statistics_and_retention_work_with_the_minimal_role()
    {
        var store = new SqlServerFeedbackStore(new SqlServerConnectionProvider(_runtimeConnection));
        var token = RandomNumberGenerator.GetBytes(32);
        var entry = new FeedbackEntry(Guid.NewGuid(), "feedback", "experience", "new", DateTimeOffset.UtcNow.AddDays(-1), "Synthetic feedback",
            null, null, null, null, true, false, false, new(), null, false, "not-applicable", null, null, null);
        await store.AddAsync(new(entry, token), default);
        FeedbackMutation M(string action) => new(Guid.NewGuid(), action, DateTimeOffset.UtcNow);

        Assert.Single((await store.ReadAsync(new(), default)).Items);
        Assert.NotNull(await store.FindAsync(entry.Id, default));
        Assert.True(await store.SetStatusAsync(entry.Id, "reviewing", M("status"), default));
        Assert.True(await store.SetPublishedAsync(entry.Id, true, M("publish"), default));
        Assert.Single(await store.ReadTestimonialsAsync(default));
        Assert.True(await store.WithdrawAsync(entry.Id, token, default));
        Assert.Equal(1, (await store.StatisticsAsync(7, DateTimeOffset.UtcNow, null, null, default)).TotalSubmissions);
        Assert.True(await store.DeleteAsync(entry.Id, M("delete"), default));
        await store.AddAsync(new(entry with { Id = Guid.NewGuid() }, token), default);
        Assert.Equal(1, await store.DeleteExpiredAsync(DateTimeOffset.UtcNow, M("retention"), default));

        Assert.True(await CountAsync("SELECT COUNT(*) FROM dbo.feedback_admin_audit") >= 3);
        foreach (var sql in new[]
        {
            "UPDATE dbo.feedback_admin_audit SET action=action",
            "DELETE FROM dbo.feedback_admin_audit",
            "UPDATE dbo.feedback_submissions SET comment=comment",
            "UPDATE dbo.admin_auth_audit SET event_type=event_type",
            "DELETE FROM dbo.admin_auth_audit",
            "INSERT INTO dbo.admin_principals(administrator_id,login_normalized,password_hash,totp_secret_protected,permissions,created_utc,updated_utc) VALUES(NEWID(),N'intruder',REPLICATE(N'x',40),0x01,1,SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET())",
            "DELETE FROM dbo.admin_principals",
            "DELETE FROM dbo.admin_sessions",
            "UPDATE dbo.admin_principals SET password_hash=password_hash",
            "UPDATE dbo.admin_principals SET permissions=permissions",
            "UPDATE dbo.admin_sessions SET expires_utc=expires_utc"
        })
            await AssertDeniedAsync(sql);
    }

    private async Task AssertDeniedAsync(string sql)
    {
        await using var connection = new SqlConnection(_runtimeConnection);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var failure = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        // 229/230 = permissão negada; 50000-range = triggers de imutabilidade (a negação é a primeira linha de defesa).
        Assert.Contains(failure.Number, new[] { 229, 230, 297 });
    }

    private async Task<int> CountAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private string Code() => Totp.Compute(_secret, _clock.GetUtcNow().ToUnixTimeSeconds());

    private sealed class Protector : IAdminTotpSecretProtector
    {
        public byte[] Protect(ReadOnlySpan<byte> value) => value.ToArray();
        public byte[]? Unprotect(byte[] value) => value.ToArray();
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _current = now;
        public override DateTimeOffset GetUtcNow() => _current;
        public void Advance(TimeSpan value) => _current += value;
    }
}
