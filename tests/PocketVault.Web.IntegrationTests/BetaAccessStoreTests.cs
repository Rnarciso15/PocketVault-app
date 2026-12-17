// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Convites, tetos, interruptor, auditoria e prazo da demonstração (ADR-0078) sobre SQL Server descartável. Dados sintéticos.</summary>
public sealed class BetaAccessStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();
    private static readonly Guid Admin = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private string Cs => _fixture.ConnectionString;
    private SqlServerEmailOutbox Outbox => new(Cs, _protection);
    private SqlServerBetaAccessStore Store => new(Cs, Outbox);
    private SqlServerAuthStore Auth => new(Cs, Outbox);
    private static TransactionalEmail Email => new("recipient@example.invalid", "Synthetic invitation", "synthetic-body", "<p>synthetic</p>");

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(Cs)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private static AdminActionContext Actor(DateTimeOffset? now = null) => new(Admin, Guid.NewGuid(), now ?? DateTimeOffset.UtcNow);
    private static byte[] Hash(int seed) => SHA256.HashData(BitConverter.GetBytes(seed).Concat(Guid.NewGuid().ToByteArray()).ToArray());

    [Fact]
    public async Task Fresh_schema_reserves_only_fifteen_gigabytes_for_cloud_storage()
    {
        var limits = await Store.GetLimitsAsync(CancellationToken.None);

        Assert.Equal(15_000_000_000L, limits.MaxStorageBytes);
    }

    [Fact]
    public async Task Reapplying_the_capacity_migration_preserves_an_admin_selected_limit()
    {
        await ExecuteAsync("UPDATE beta_access_settings SET max_storage_bytes=9000000000 WHERE singleton=1");
        await ExecuteAsync("DELETE FROM dbo.__EFMigrationsHistory WHERE MigrationId=N'20261115000100_AcademicCloudStorageCapacity'");

        await new SqlServerAuthSchemaMigrator(new(Cs)).MigrateAsync();

        Assert.Equal(9_000_000_000L, (await Store.GetLimitsAsync(CancellationToken.None)).MaxStorageBytes);
    }

    [Fact]
    public async Task Reapplying_the_capacity_migration_clamps_legacy_limits_to_academic_ceilings()
    {
        await ExecuteAsync("""
            ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_accounts;
            ALTER TABLE dbo.beta_access_settings DROP CONSTRAINT CK_beta_access_settings_storage;
            UPDATE dbo.beta_access_settings SET max_active_accounts=40,max_storage_bytes=20000000000 WHERE singleton=1;
            ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_accounts CHECK(max_active_accounts BETWEEN 1 AND 1000000);
            ALTER TABLE dbo.beta_access_settings ADD CONSTRAINT CK_beta_access_settings_storage CHECK(max_storage_bytes>0);
            DELETE FROM dbo.__EFMigrationsHistory WHERE MigrationId=N'20261115000100_AcademicCloudStorageCapacity';
            """);

        await new SqlServerAuthSchemaMigrator(new(Cs)).MigrateAsync();

        var limits = await Store.GetLimitsAsync(CancellationToken.None);
        Assert.Equal(25, limits.MaxActiveAccounts);
        Assert.Equal(15_000_000_000L, limits.MaxStorageBytes);
    }

    [Fact]
    public async Task Direct_limit_writes_cannot_exceed_academic_ceilings()
    {
        var accountError = await Assert.ThrowsAsync<SqlException>(() =>
            ExecuteAsync("UPDATE dbo.beta_access_settings SET max_active_accounts=26 WHERE singleton=1"));
        var storageError = await Assert.ThrowsAsync<SqlException>(() =>
            ExecuteAsync("UPDATE dbo.beta_access_settings SET max_storage_bytes=15000000001 WHERE singleton=1"));

        Assert.Equal(547, accountError.Number);
        Assert.Equal(547, storageError.Number);
    }

    [Fact]
    public async Task Store_limit_updates_cannot_exceed_academic_ceilings()
    {
        Assert.False(await Store.UpdateLimitsAsync(26, 15_000_000_000, Actor(), CancellationToken.None));
        Assert.False(await Store.UpdateLimitsAsync(25, 15_000_000_001, Actor(), CancellationToken.None));

        var limits = await Store.GetLimitsAsync(CancellationToken.None);
        Assert.Equal(25, limits.MaxActiveAccounts);
        Assert.Equal(15_000_000_000L, limits.MaxStorageBytes);
    }

    private async Task<(Guid Id, byte[] Hash)> CreateAsync(string label = "synthetic", TransactionalEmail? email = null, DateTimeOffset? now = null)
    {
        var id = Guid.NewGuid();
        var hash = Hash(1);
        var actor = Actor(now);
        var outcome = await Store.CreateInviteAsync(id, hash, label, actor, actor.Now.AddDays(14), email, null, CancellationToken.None);
        Assert.Equal(InviteCreateOutcome.Created, outcome);
        return (id, hash);
    }

    private async Task<Guid?> RegisterAsync(byte[] inviteHash, string email, DateTimeOffset? now = null, bool corruptEnrollment = false)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        var pending = await Auth.CreateInvitedPendingRegistrationAsync(inviteHash, email, "synthetic-password-hash-for-invite-tests", at, at.AddMinutes(10), CancellationToken.None);
        if (pending is null) return null;
        var enrollment = await new SqlServerTotpStore(Cs, Guid.NewGuid()).CreateRegistrationEnrollmentAsync(pending.RegistrationId, [1, 2, 3, 4], CancellationToken.None);
        return await Auth.CompletePendingRegistrationAsync(pending.RegistrationId, corruptEnrollment ? Guid.NewGuid() : enrollment, 7, Guid.NewGuid(), at, CancellationToken.None);
    }

    [Fact]
    public async Task The_invite_keeps_only_the_code_hash_and_never_the_recipient_email()
    {
        var (id, hash) = await CreateAsync(email: Email);

        Assert.Equal(Convert.ToHexString(hash), await Scalar<string>("SELECT CONVERT(varchar(64),code_hash,2) FROM account_invites WHERE invite_id=@a", id));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM account_invites WHERE CONCAT(label,N'|',CONVERT(nvarchar(64),invite_id)) LIKE N'%@%' OR CONCAT(label,N'|',CONVERT(nvarchar(64),invite_id)) LIKE N'%example.invalid%'"));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM transactional_email_outbox WHERE state='pending' AND payload IS NOT NULL"));
        var raw = await Scalar<byte[]>("SELECT payload FROM transactional_email_outbox");
        Assert.DoesNotContain("recipient@example.invalid", System.Text.Encoding.UTF8.GetString(raw));
        var detail = await Scalar<int>("SELECT COUNT(*) FROM beta_access_audit WHERE CONCAT(detail,N'') LIKE N'%@%'");
        Assert.Equal(0, detail);
        var invite = await Store.FindInviteAsync(id, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(InviteStatus.Pending, invite!.Status);
        Assert.Equal(14, Math.Round((invite.ExpiresUtc - invite.CreatedUtc).TotalDays));
    }

    [Fact]
    public async Task A_full_email_queue_fails_the_creation_and_leaves_no_invite_behind()
    {
        await Outbox.EnqueueAsync(Email, CancellationToken.None);
        await ExecuteAsync("INSERT INTO transactional_email_outbox(message_id,account_id,payload,state,attempts,created_utc,expires_utc,next_attempt_utc,failure_code) SELECT TOP 1000 NEWID(),NULL,(SELECT TOP 1 payload FROM transactional_email_outbox),'pending',0,SYSDATETIMEOFFSET(),DATEADD(hour,1,SYSDATETIMEOFFSET()),SYSDATETIMEOFFSET(),NULL FROM sys.all_objects a CROSS JOIN sys.all_columns b");
        var actor = Actor();

        var outcome = await Store.CreateInviteAsync(Guid.NewGuid(), Hash(2), "full", actor, actor.Now.AddDays(14), Email, null, CancellationToken.None);

        Assert.Equal(InviteCreateOutcome.EmailQueueFull, outcome);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM account_invites"));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM beta_access_audit"));
    }

    [Fact]
    public async Task Repeating_the_same_invite_id_never_creates_a_second_invite_or_email()
    {
        var id = Guid.NewGuid();
        var actor = Actor();
        Assert.Equal(InviteCreateOutcome.Created, await Store.CreateInviteAsync(id, Hash(3), null, actor, actor.Now.AddDays(14), Email, null, CancellationToken.None));
        Assert.Equal(InviteCreateOutcome.AlreadyExists, await Store.CreateInviteAsync(id, Hash(4), null, actor, actor.Now.AddDays(14), Email, null, CancellationToken.None));

        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM account_invites"));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM transactional_email_outbox"));
    }

    [Fact]
    public async Task Invited_registration_creates_the_account_its_own_vault_and_totp_and_spends_the_invite_exactly_once()
    {
        var (id, hash) = await CreateAsync();

        var account = await RegisterAsync(hash, "NEW-ONE@EXAMPLE.INVALID");

        Assert.NotNull(account);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM accounts WHERE account_id=@a AND status=1", account!.Value));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM vault_memberships WHERE account_id=@a AND role=1", account.Value));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM totp_credentials WHERE account_id=@a", account.Value));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM vaults v JOIN vault_memberships m ON m.vault_id=v.vault_id WHERE m.account_id=@a", account.Value));
        Assert.Equal(account.Value, await Scalar<Guid>("SELECT used_by_account_id FROM account_invites WHERE invite_id=@a", id));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM beta_access_audit WHERE action=N'invite-consumed' AND invite_id=@a AND administrator_id IS NULL", id));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM bootstrap_state WHERE consumed_utc IS NULL"));

        Assert.Null(await RegisterAsync(hash, "NEW-TWO@EXAMPLE.INVALID"));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM accounts"));
        Assert.Equal(InviteStatus.Used, (await Store.FindInviteAsync(id, DateTimeOffset.UtcNow, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task The_invited_account_resolves_its_own_vault_and_the_preferred_one_wins_when_owned()
    {
        var (_, hash) = await CreateAsync();
        var account = (await RegisterAsync(hash, "OWN-VAULT@EXAMPLE.INVALID"))!.Value;
        var own = await Scalar<Guid>("SELECT vault_id FROM vault_memberships WHERE account_id=@a", account);
        var configured = Guid.NewGuid();

        Assert.Equal(own, await Auth.FindOwnedVaultIdAsync(account, configured, CancellationToken.None));
        Assert.Equal(own, await Auth.FindOwnedVaultIdAsync(account, own, CancellationToken.None));
        Assert.Null(await Auth.FindOwnedVaultIdAsync(Guid.NewGuid(), configured, CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_confirmations_of_pending_registrations_spend_the_invite_for_exactly_one_account()
    {
        var (id, hash) = await CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var ready = new List<(PendingAccountRegistration Pending, Guid Enrollment)>();
        for (var index = 0; index < 6; index++)
        {
            var pending = await Auth.CreateInvitedPendingRegistrationAsync(hash, $"RACE-{index}@EXAMPLE.INVALID", "synthetic-password-hash-for-invite-tests", now, now.AddMinutes(10), CancellationToken.None);
            Assert.NotNull(pending);
            ready.Add((pending!, await new SqlServerTotpStore(Cs, Guid.NewGuid()).CreateRegistrationEnrollmentAsync(pending.RegistrationId, [1, 2, 3, 4], CancellationToken.None)));
        }

        var results = await Task.WhenAll(ready.Select(item => Auth.CompletePendingRegistrationAsync(item.Pending.RegistrationId, item.Enrollment, 9, Guid.NewGuid(), now, CancellationToken.None)));

        Assert.Single(results, result => result is not null);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM accounts"));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM account_invites WHERE invite_id=@a AND used_utc IS NOT NULL", id));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM vault_memberships"));
    }

    [Fact]
    public async Task A_failed_registration_does_not_spend_the_invite()
    {
        var (id, hash) = await CreateAsync();

        Assert.Null(await RegisterAsync(hash, "FAIL-ONE@EXAMPLE.INVALID", corruptEnrollment: true));

        Assert.Equal(InviteStatus.Pending, (await Store.FindInviteAsync(id, DateTimeOffset.UtcNow, CancellationToken.None))!.Status);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM accounts"));
        Assert.NotNull(await RegisterAsync(hash, "FAIL-TWO@EXAMPLE.INVALID"));
    }

    [Fact]
    public async Task Invalid_expired_revoked_and_used_invites_are_all_refused_alike()
    {
        var (expiredId, expired) = await CreateAsync("expired", now: DateTimeOffset.UtcNow.AddDays(-15));
        var (revokedId, revoked) = await CreateAsync("revoked");
        var (usedId, used) = await CreateAsync("used");
        Assert.True(await Store.RevokeInviteAsync(revokedId, Actor(), CancellationToken.None));
        Assert.NotNull(await RegisterAsync(used, "USED-FIRST@EXAMPLE.INVALID"));
        var now = DateTimeOffset.UtcNow;

        foreach (var (hash, email) in new[] { (Hash(5), "A@EXAMPLE.INVALID"), (expired, "B@EXAMPLE.INVALID"), (revoked, "C@EXAMPLE.INVALID"), (used, "D@EXAMPLE.INVALID") })
            Assert.Null(await Auth.CreateInvitedPendingRegistrationAsync(hash, email, "synthetic-password-hash-for-invite-tests", now, now.AddMinutes(10), CancellationToken.None));

        Assert.Equal(InviteStatus.Expired, (await Store.FindInviteAsync(expiredId, now, CancellationToken.None))!.Status);
        Assert.Equal(InviteStatus.Revoked, (await Store.FindInviteAsync(revokedId, now, CancellationToken.None))!.Status);
        Assert.Equal(InviteStatus.Used, (await Store.FindInviteAsync(usedId, now, CancellationToken.None))!.Status);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM pending_account_registrations WHERE consumed_utc IS NULL"));
    }

    [Fact]
    public async Task A_revoked_invite_cannot_complete_a_registration_that_was_already_pending()
    {
        var (id, hash) = await CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var pending = await Auth.CreateInvitedPendingRegistrationAsync(hash, "LATE@EXAMPLE.INVALID", "synthetic-password-hash-for-invite-tests", now, now.AddMinutes(10), CancellationToken.None);
        var enrollment = await new SqlServerTotpStore(Cs, Guid.NewGuid()).CreateRegistrationEnrollmentAsync(pending!.RegistrationId, [1, 2, 3, 4], CancellationToken.None);
        Assert.True(await Store.RevokeInviteAsync(id, Actor(), CancellationToken.None));

        Assert.Null(await Auth.CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 1, Guid.NewGuid(), now, CancellationToken.None));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM accounts"));
    }

    [Fact]
    public async Task The_active_account_ceiling_refuses_new_invites_and_new_registrations_and_a_confirmation_over_the_ceiling_keeps_the_invite()
    {
        var (id, hash) = await CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var pending = await Auth.CreateInvitedPendingRegistrationAsync(hash, "CEIL-ONE@EXAMPLE.INVALID", "synthetic-password-hash-for-invite-tests", now, now.AddMinutes(10), CancellationToken.None);
        var enrollment = await new SqlServerTotpStore(Cs, Guid.NewGuid()).CreateRegistrationEnrollmentAsync(pending!.RegistrationId, [1, 2, 3, 4], CancellationToken.None);
        await ExecuteAsync("INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified) VALUES(NEWID(),N'x',1,N'OTHER@EXAMPLE.INVALID',N'synthetic',1)");
        Assert.True(await Store.UpdateLimitsAsync(1, 15_000_000_000, Actor(), CancellationToken.None));

        Assert.Null(await Auth.CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 1, Guid.NewGuid(), now, CancellationToken.None));
        Assert.Equal(InviteStatus.Pending, (await Store.FindInviteAsync(id, now, CancellationToken.None))!.Status);
        Assert.Null(await Auth.CreateInvitedPendingRegistrationAsync(hash, "CEIL-TWO@EXAMPLE.INVALID", "synthetic-password-hash-for-invite-tests", now, now.AddMinutes(10), CancellationToken.None));
        var actor = Actor();
        Assert.Equal(InviteCreateOutcome.AccountCeilingReached,
            await Store.CreateInviteAsync(Guid.NewGuid(), Hash(6), null, actor, actor.Now.AddDays(14), null, null, CancellationToken.None));

        Assert.True(await Store.UpdateLimitsAsync(2, 15_000_000_000, Actor(), CancellationToken.None));
        Assert.NotNull(await RegisterAsync(hash, "CEIL-THREE@EXAMPLE.INVALID"));
    }

    [Fact]
    public async Task The_emergency_stop_blocks_invites_and_registration_and_both_directions_are_audited()
    {
        var (_, hash) = await CreateAsync();
        Assert.True(await Store.SetEmergencyStopAsync(true, Actor(), CancellationToken.None));
        var actor = Actor();

        Assert.Equal(InviteCreateOutcome.EmergencyStop, await Store.CreateInviteAsync(Guid.NewGuid(), Hash(7), null, actor, actor.Now.AddDays(14), null, null, CancellationToken.None));
        Assert.Null(await RegisterAsync(hash, "STOP@EXAMPLE.INVALID"));
        Assert.True((await Store.GetLimitsAsync(CancellationToken.None)).EmergencyStop);

        Assert.True(await Store.SetEmergencyStopAsync(false, Actor(), CancellationToken.None));
        Assert.NotNull(await RegisterAsync(hash, "STOP-OFF@EXAMPLE.INVALID"));
        var actions = (await Store.ReadAuditAsync(0, 50, CancellationToken.None)).Select(entry => entry.Action).ToArray();
        Assert.Contains("emergency-stop-set", actions);
        Assert.Contains("emergency-stop-cleared", actions);
    }

    [Fact]
    public async Task Resend_revokes_the_old_invite_and_creates_a_new_one_and_is_refused_for_a_spent_invite()
    {
        var (oldId, oldHash) = await CreateAsync("resend", Email);
        var newId = Guid.NewGuid();
        var actor = Actor();

        Assert.Equal(InviteCreateOutcome.Created, await Store.CreateInviteAsync(newId, Hash(8), "resend", actor, actor.Now.AddDays(14), Email, oldId, CancellationToken.None));

        Assert.Equal(InviteStatus.Revoked, (await Store.FindInviteAsync(oldId, DateTimeOffset.UtcNow, CancellationToken.None))!.Status);
        Assert.Equal(InviteStatus.Pending, (await Store.FindInviteAsync(newId, DateTimeOffset.UtcNow, CancellationToken.None))!.Status);
        Assert.Null(await RegisterAsync(oldHash, "OLD@EXAMPLE.INVALID"));
        Assert.Equal(InviteCreateOutcome.NotReplaceable,
            await Store.CreateInviteAsync(Guid.NewGuid(), Hash(9), null, actor, actor.Now.AddDays(14), null, oldId, CancellationToken.None));
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM account_invites"));
    }

    [Fact]
    public async Task The_unverified_ceiling_refuses_invited_registrations_and_new_invites_but_the_verified_ceiling_is_untouched()
    {
        var limited = new AccountLimitsOptions { MaxUnverifiedAccounts = 2 };
        var auth = new SqlServerAuthStore(Cs, Outbox, limited);
        var store = new SqlServerBetaAccessStore(Cs, Outbox, limited);
        var hashes = new List<byte[]>();
        for (var index = 0; index < 4; index++) hashes.Add((await CreateAsync($"unv{index}")).Hash);

        async Task<Guid?> Register(byte[] hash, string email)
        {
            var at = DateTimeOffset.UtcNow;
            var pending = await auth.CreateInvitedPendingRegistrationAsync(hash, email, "synthetic-password-hash-for-invite-tests", at, at.AddMinutes(10), CancellationToken.None);
            if (pending is null) return null;
            var enrollment = await new SqlServerTotpStore(Cs, Guid.NewGuid()).CreateRegistrationEnrollmentAsync(pending.RegistrationId, [1, 2, 3, 4], CancellationToken.None);
            return await auth.CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 7, Guid.NewGuid(), at, CancellationToken.None);
        }

        Assert.NotNull(await Register(hashes[0], "UNV-ONE@EXAMPLE.INVALID"));
        Assert.NotNull(await Register(hashes[1], "UNV-TWO@EXAMPLE.INVALID"));
        // Teto das por verificar cheio: o início do registo convidado e a criação de convites recusam, sem rasto do email.
        Assert.Null(await Register(hashes[2], "UNV-THREE@EXAMPLE.INVALID"));
        Assert.Null(await Register(hashes[3], "UNV-ONE@EXAMPLE.INVALID"));
        Assert.Equal(InviteCreateOutcome.AccountCeilingReached, await store.CreateInviteAsync(Guid.NewGuid(), Hash(99), "over", Actor(), DateTimeOffset.UtcNow.AddDays(1), null, null, CancellationToken.None));
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM accounts WHERE status=1 AND email_verified=0"));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM pending_account_registrations WHERE email_normalized IN (N'UNV-THREE@EXAMPLE.INVALID')"));
    }

    [Fact]
    public async Task Usage_reports_verified_and_unverified_accounts_separately()
    {
        await CustomerAccountTestData.SeedAsync(_fixture);
        var (_, hash) = await CreateAsync("unverified");
        Assert.NotNull(await RegisterAsync(hash, "SPLIT@EXAMPLE.INVALID"));
        await ExecuteAsync("UPDATE accounts SET email_verified=1 WHERE email_normalized<>N'SPLIT@EXAMPLE.INVALID' AND status=1");
        var verified = await Scalar<int>("SELECT COUNT(*) FROM accounts WHERE status=1 AND email_verified=1");

        var usage = await Store.GetUsageAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(1, usage.UnverifiedAccounts);
        Assert.Equal(verified, usage.VerifiedAccounts);
        Assert.True(usage.VerifiedAccounts >= 1);
        Assert.Equal(usage.ActiveAccounts, usage.VerifiedAccounts + usage.UnverifiedAccounts);
    }

    [Fact]
    public async Task Usage_counts_each_invite_status_the_active_accounts_and_the_global_storage()
    {
        await CustomerAccountTestData.SeedAsync(_fixture);
        await CreateAsync("pending");
        var (revokedId, _) = await CreateAsync("revoked");
        await Store.RevokeInviteAsync(revokedId, Actor(), CancellationToken.None);
        var (_, usedHash) = await CreateAsync("used");
        await CreateAsync("expired", now: DateTimeOffset.UtcNow.AddDays(-20));
        Assert.NotNull(await RegisterAsync(usedHash, "USAGE@EXAMPLE.INVALID"));

        var usage = await Store.GetUsageAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(1, usage.PendingInvites);
        Assert.Equal(1, usage.UsedInvites);
        Assert.Equal(1, usage.RevokedInvites);
        Assert.Equal(1, usage.ExpiredInvites);
        Assert.Equal(4, usage.ActiveAccounts);
        Assert.Equal(66, usage.StorageBytes);
    }

    [Fact]
    public async Task The_gate_closes_registration_and_uploads_at_the_storage_ceiling_and_when_the_switch_is_on()
    {
        await CustomerAccountTestData.SeedAsync(_fixture);
        var time = new FixedTime(DateTimeOffset.UtcNow);
        var gate = new BetaAccessGate(Store, time);
        Assert.True(await gate.UploadsOpenAsync(CancellationToken.None));

        Assert.True(await Store.UpdateLimitsAsync(25, 66, Actor(), CancellationToken.None));
        time.Advance(TimeSpan.FromSeconds(31));
        Assert.False(await gate.RegistrationOpenAsync(CancellationToken.None));
        Assert.False(await gate.UploadsOpenAsync(CancellationToken.None));

        Assert.True(await Store.UpdateLimitsAsync(25, 67, Actor(), CancellationToken.None));
        gate.Invalidate();
        Assert.True(await gate.UploadsOpenAsync(CancellationToken.None));
        Assert.True(await Store.SetEmergencyStopAsync(true, Actor(), CancellationToken.None));
        gate.Invalidate();
        Assert.False(await gate.UploadsOpenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_global_storage_limit_cannot_be_lowered_below_current_logical_usage()
    {
        await CustomerAccountTestData.SeedAsync(_fixture);

        Assert.False(await Store.UpdateLimitsAsync(25, 65, Actor(), CancellationToken.None));
        Assert.Equal(15_000_000_000L, (await Store.GetLimitsAsync(CancellationToken.None)).MaxStorageBytes);
    }

    [Fact]
    public async Task The_gate_fails_closed_when_the_store_is_unavailable()
    {
        var gate = new BetaAccessGate(new SqlServerBetaAccessStore("Server=127.0.0.1,1;Database=x;Connect Timeout=1;Encrypt=false", Outbox));
        Assert.False(await gate.UploadsOpenAsync(CancellationToken.None));
        Assert.False(await gate.RegistrationOpenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_audit_records_every_administrative_action_without_secrets_and_cannot_be_changed()
    {
        var (id, _) = await CreateAsync("audited", Email);
        await Store.RevokeInviteAsync(id, Actor(), CancellationToken.None);
        await Store.UpdateLimitsAsync(25, 15_000_000_000, Actor(), CancellationToken.None);

        var entries = await Store.ReadAuditAsync(0, 50, CancellationToken.None);

        Assert.Equal(new[] { "invite-created", "invite-revoked", "limits-updated" }.Order(), entries.Select(e => e.Action).Order());
        Assert.All(entries, entry => Assert.Equal(Admin, entry.AdministratorId));
        Assert.All(entries, entry => Assert.DoesNotContain("@", entry.Detail ?? ""));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync("UPDATE beta_access_audit SET detail=N'tampered'"));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync("DELETE FROM beta_access_audit"));
    }


    [Fact]
    public async Task The_Desktop_client_limit_counts_only_active_clients_and_holds_under_concurrency()
    {
        var (account, vault) = await InsertAccountWithVaultAsync("DEVICES@EXAMPLE.INVALID");
        var clients = new SqlServerDesktopClientStore(Cs, maximumActiveClients: 3);
        var first = Guid.NewGuid();
        Assert.NotNull(await clients.CreateAsync(account, vault, first, "one", CancellationToken.None));
        Assert.NotNull(await clients.CreateAsync(account, vault, Guid.NewGuid(), "two", CancellationToken.None));
        Assert.NotNull(await clients.CreateAsync(account, vault, Guid.NewGuid(), "three", CancellationToken.None));

        await Assert.ThrowsAsync<DesktopClientLimitReachedException>(() => clients.CreateAsync(account, vault, Guid.NewGuid(), "four", CancellationToken.None));

        Assert.True(await clients.RevokeAsync(account, first, CancellationToken.None));
        Assert.NotNull(await clients.CreateAsync(account, vault, Guid.NewGuid(), "five", CancellationToken.None));
        await ExecuteAsync("UPDATE desktop_clients SET expires_utc=DATEADD(day,-1,SYSDATETIMEOFFSET()), created_utc=DATEADD(day,-100,SYSDATETIMEOFFSET()) WHERE display_name=N'two'");
        Assert.NotNull(await clients.CreateAsync(account, vault, Guid.NewGuid(), "six", CancellationToken.None));

        var (otherAccount, otherVault) = await InsertAccountWithVaultAsync("DEVICES-2@EXAMPLE.INVALID");
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            try { return await clients.CreateAsync(otherAccount, otherVault, Guid.NewGuid(), $"race-{index}", CancellationToken.None) is not null; }
            catch (DesktopClientLimitReachedException) { return false; }
        }));
        Assert.Equal(3, outcomes.Count(created => created));
        Assert.Equal(3, await Scalar<int>("SELECT COUNT(*) FROM desktop_clients WHERE account_id=@a AND revoked_utc IS NULL", otherAccount));
        Assert.Equal(3, await Scalar<int>("SELECT COUNT(*) FROM desktop_clients WHERE account_id=@a AND revoked_utc IS NULL AND expires_utc>SYSDATETIMEOFFSET()", account));
    }

    private async Task<Guid> InsertAccountAsync(string email)
    {
        var account = Guid.NewGuid();
        await ExecuteAsync("INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@a,N'x',1,@e,N'synthetic'); INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@a,@e,NEWID(),'verify',SYSDATETIMEOFFSET())", account, email);
        return account;
    }

    private async Task<(Guid Account, Guid Vault)> InsertAccountWithVaultAsync(string email)
    {
        var account = await InsertAccountAsync(email);
        var vault = Guid.NewGuid();
        await ExecuteAsync("INSERT INTO vaults(vault_id) VALUES(@v); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@a,@v,1)", account, vault: vault);
        return (account, vault);
    }

    private async Task ExecuteAsync(string sql, Guid? a = null, string? email = null, Guid? vault = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (a is { } id) command.Parameters.AddWithValue("@a", id);
        if (email is not null) command.Parameters.AddWithValue("@e", email);
        if (vault is { } v) command.Parameters.AddWithValue("@v", v);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<T> Scalar<T>(string sql, Guid? a = null)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (a is { } id) command.Parameters.AddWithValue("@a", id);
        var value = await command.ExecuteScalarAsync();
        return (T)Convert.ChangeType(value!, typeof(T) == typeof(Guid) || typeof(T) == typeof(byte[]) ? value!.GetType() : typeof(T));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
