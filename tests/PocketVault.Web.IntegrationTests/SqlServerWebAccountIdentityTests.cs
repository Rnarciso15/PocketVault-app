// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using Microsoft.Data.SqlClient;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerWebAccountIdentityTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _initialVaultId = Guid.NewGuid();
    private SqlServerAuthStore _store = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _store = new SqlServerAuthStore(_fixture.ConnectionString);
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task NormalizesEmailAndEnforcesFilteredUniqueness()
    {
        var normalized = AccountEmail.Normalize("  Test.User@example.com  ");
        Assert.Equal("TEST.USER@EXAMPLE.COM", normalized);

        var now = DateTimeOffset.UtcNow;
        var first = await _store.CreatePendingRegistrationAsync(
            _initialVaultId, normalized!, "synthetic-password-hash-a", now, now.AddMinutes(10), CancellationToken.None);
        var duplicate = await _store.CreatePendingRegistrationAsync(
            _initialVaultId, AccountEmail.Normalize("test.user@example.com")!, "synthetic-password-hash-b", now, now.AddMinutes(10), CancellationToken.None);

        Assert.NotNull(first);
        Assert.Null(duplicate);
    }

    [Fact]
    public async Task ExpiresPendingRegistration()
    {
        var now = DateTimeOffset.UtcNow;
        var pending = await _store.CreatePendingRegistrationAsync(
            _initialVaultId, AccountEmail.Normalize("EXPIRES@example.com")!, "synthetic-password-hash", now, now.AddMinutes(1), CancellationToken.None);

        Assert.NotNull(pending);
        Assert.Null(await _store.FindPendingRegistrationAsync(pending.RegistrationId, now.AddMinutes(2), CancellationToken.None));
    }

    [Fact]
    public async Task DoesNotAuthorizePendingRegistration()
    {
        var now = DateTimeOffset.UtcNow;
        var pending = await _store.CreatePendingRegistrationAsync(
            _initialVaultId, AccountEmail.Normalize("PENDING@example.com")!, "synthetic-password-hash", now, now.AddMinutes(10), CancellationToken.None);

        Assert.NotNull(pending);
        Assert.Null(await _store.FindByEmailAsync("PENDING@example.com", CancellationToken.None));
        Assert.False(await _store.HasOwnerAccessAsync(pending.AccountId, _initialVaultId, CancellationToken.None));
        Assert.Null(await _store.ResolveSessionAsync("synthetic-no-session", CancellationToken.None));
    }

    [Fact]
    public async Task MigrationPreservesLegacyAccountsMembershipsAndSessions()
    {
        var legacyAccountId = Guid.NewGuid();
        var sessionHash = System.Security.Cryptography.SHA256.HashData("synthetic-session"u8.ToArray());
        try
        {
            await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO accounts(account_id,display_name,status,email_verified) VALUES(@account,N'Legacy synthetic',1,1); INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1); INSERT INTO web_sessions(token_hash,account_id,created_utc,expires_utc) VALUES(@hash,@account,SYSDATETIMEOFFSET(),DATEADD(hour,8,SYSDATETIMEOFFSET()));";
                command.Parameters.Add("@account", SqlDbType.UniqueIdentifier).Value = legacyAccountId;
                command.Parameters.Add("@vault", SqlDbType.UniqueIdentifier).Value = _initialVaultId;
                command.Parameters.Add("@hash", SqlDbType.VarBinary, 32).Value = sessionHash;
                await command.ExecuteNonQueryAsync();
            }

            // Recreate a pre-credential schema while preserving legacy owner/session rows.
            await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = @"
DROP TABLE family_member_avatars;
DELETE FROM __EFMigrationsHistory WHERE MigrationId=N'20261124000100_FamilyAvatarsAndRegistrationNames';
DROP TABLE cloud_storage_usage;
DELETE FROM __EFMigrationsHistory WHERE MigrationId=N'20261116000100_CloudStorageUsage';
DROP TABLE pro_cloud_demo_terms;
DROP TABLE beta_access_audit;
DROP TABLE beta_access_settings;
ALTER TABLE pending_account_registrations DROP CONSTRAINT FK_pending_account_registrations_invite;
ALTER TABLE pending_account_registrations DROP CONSTRAINT CK_pending_academic_plan;
ALTER TABLE pending_account_registrations DROP COLUMN academic_plan;
ALTER TABLE pending_account_registrations DROP COLUMN invite_id;
DROP TABLE academic_account_onboarding;
DELETE FROM __EFMigrationsHistory WHERE MigrationId=N'20261114000100_AcademicAccountOnboarding';
DROP TABLE account_invites;
DELETE FROM __EFMigrationsHistory WHERE MigrationId=N'20261111000200_BetaInvitesAndLimits';
DELETE FROM __EFMigrationsHistory WHERE MigrationId=N'20261115000100_AcademicCloudStorageCapacity';
DELETE FROM web_schema_migrations WHERE migration_id=N'20261019_account_credentials';
DROP INDEX ux_accounts_email_normalized ON accounts;
DROP TABLE account_login_challenges;
ALTER TABLE totp_enrollments DROP CONSTRAINT FK_totp_enrollments_pending_registration;
DROP INDEX ux_totp_enrollments_registration ON totp_enrollments;
ALTER TABLE totp_enrollments DROP COLUMN registration_id;
DROP TABLE pending_account_registrations;
ALTER TABLE accounts DROP CONSTRAINT CK_accounts_credentials_pair;
ALTER TABLE accounts DROP COLUMN email_normalized, password_hash;";
                await command.ExecuteNonQueryAsync();
            }

            await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();

            await using var verify = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var check = verify.CreateCommand();
            check.CommandText = "SELECT a.email_normalized,a.password_hash,COUNT(DISTINCT m.vault_id),COUNT(DISTINCT s.token_hash) FROM accounts a LEFT JOIN vault_memberships m ON m.account_id=a.account_id LEFT JOIN web_sessions s ON s.account_id=a.account_id WHERE a.account_id=@account GROUP BY a.email_normalized,a.password_hash;";
            check.Parameters.Add("@account", SqlDbType.UniqueIdentifier).Value = legacyAccountId;
            await using var reader = await check.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.True(reader.IsDBNull(0));
            Assert.True(reader.IsDBNull(1));
            Assert.Equal(1, reader.GetInt32(2));
            Assert.Equal(1, reader.GetInt32(3));
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(sessionHash);
        }
    }

    [Fact]
    public async Task ConcurrentOwnerClaimsCreateAtMostOneMembership()
    {
        var now = DateTimeOffset.UtcNow;
        var first = await _store.CreatePendingRegistrationAsync(
            _initialVaultId, AccountEmail.Normalize("FIRST@example.com")!, "synthetic-password-hash-a", now, now.AddMinutes(10), CancellationToken.None);
        var second = await _store.CreatePendingRegistrationAsync(
            _initialVaultId, AccountEmail.Normalize("SECOND@example.com")!, "synthetic-password-hash-b", now, now.AddMinutes(10), CancellationToken.None);
        Assert.NotNull(first);
        Assert.NotNull(second);
        var firstEnrollmentId = Guid.NewGuid();
        var secondEnrollmentId = Guid.NewGuid();

        await InsertTotpEnrollmentAsync(first.RegistrationId, firstEnrollmentId);
        await InsertTotpEnrollmentAsync(second.RegistrationId, secondEnrollmentId);

        var outcomes = await Task.WhenAll(
            _store.CompletePendingRegistrationAsync(first.RegistrationId, firstEnrollmentId, 100, _initialVaultId, now, CancellationToken.None),
            _store.CompletePendingRegistrationAsync(second.RegistrationId, secondEnrollmentId, 101, _initialVaultId, now, CancellationToken.None));

        Assert.Single(outcomes, accountId => accountId is not null);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM vault_memberships WHERE vault_id=@vault AND role=1;";
        command.Parameters.Add("@vault", SqlDbType.UniqueIdentifier).Value = _initialVaultId;
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    private async Task InsertTotpEnrollmentAsync(Guid registrationId, Guid enrollmentId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO totp_enrollments(enrollment_id,account_id,registration_id,secret_protected,expires_utc,consumed_utc) VALUES(@id,NULL,@registration,@secret,DATEADD(minute,10,SYSDATETIMEOFFSET()),NULL);";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = enrollmentId;
        command.Parameters.Add("@registration", SqlDbType.UniqueIdentifier).Value = registrationId;
        command.Parameters.Add("@secret", SqlDbType.VarBinary, 1024).Value = new byte[] { 0x01, 0x02, 0x03 };
        await command.ExecuteNonQueryAsync();
    }
}
