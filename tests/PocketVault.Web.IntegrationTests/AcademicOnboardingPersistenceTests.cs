// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Auth.Onboarding;
using PocketVault.Web.Infrastructure.Auth.Onboarding;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Infrastructure.Email;
using Microsoft.AspNetCore.DataProtection;

namespace PocketVault.Web.IntegrationTests;

public sealed class AcademicOnboardingPersistenceTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new(_fixture.ConnectionString)).MigrateAsync();
    }
    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task LedgerIsDurableAndStaleWritesCannotDiscardProofs()
    {
        var data = await CustomerAccountTestData.SeedAsync(_fixture);
        var store = new SqlServerAcademicOnboardingStore(_fixture.ConnectionString);
        var state = AcademicOnboarding.Start(data.AccountA);
        Assert.True(await store.CreateAsync(state, default));
        Assert.False(await store.CreateAsync(state, default));
        Assert.True(await store.TryUpdateAsync(state.ConfirmMfa(), 0, default));
        Assert.False(await store.TryUpdateAsync(state.ConfirmEmail(), 0, default));
        Assert.False(await store.TryUpdateAsync(state, 1, default));
        var restored = await new SqlServerAcademicOnboardingStore(_fixture.ConnectionString).ReadAsync(data.AccountA, default);
        Assert.NotNull(restored);
        Assert.Equal(1, restored.Revision);
        Assert.True(restored.State.Snapshot().MfaConfirmed);
        Assert.False(restored.State.Snapshot().EmailConfirmed);
        Assert.Null(await store.ReadAsync(data.AccountB, default));
    }

    [Fact]
    public async Task ActivationAndNotificationCommitTogetherAndRepeatedReconciliationDoesNotDuplicateMail()
    {
        var data = await CustomerAccountTestData.SeedAsync(_fixture);
        var outbox = new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider());
        var store = new SqlServerAcademicOnboardingStore(_fixture.ConnectionString, outbox);
        var state = AcademicOnboarding.Start(data.AccountA);
        Assert.True(await store.CreateAsync(state, default));
        Assert.True(await store.TryUpdateAsync(state.ConfirmMfa(), 0, default));
        var service = new AcademicOnboardingService(store, new SqlServerAuthStore(_fixture.ConnectionString), TimeProvider.System);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TRIGGER dbo.synthetic_reject_activation_mail ON dbo.transactional_email_outbox AFTER INSERT AS BEGIN THROW 51000, 'Synthetic delivery queue fault.',1; END;";
        await command.ExecuteNonQueryAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => service.ReconcileAsync(data.AccountA, default));
        Assert.Null((await store.ReadAsync(data.AccountA, default))!.State.ActivatedUtc);
        command.CommandText = "DROP TRIGGER dbo.synthetic_reject_activation_mail;";
        await command.ExecuteNonQueryAsync();
        Assert.NotNull((await service.ReconcileAsync(data.AccountA, default))!.ActivatedUtc);
        await service.ReconcileAsync(data.AccountA, default);
        command.CommandText = "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE account_id=@account;";
        command.Parameters.AddWithValue("@account", data.AccountA);
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task AProofRecordedBeforeAnEmailChangeCannotActivateTheCurrentUnverifiedEmail()
    {
        var data = await CustomerAccountTestData.SeedAsync(_fixture);
        var store = new SqlServerAcademicOnboardingStore(_fixture.ConnectionString);
        var state = AcademicOnboarding.Start(data.AccountA);
        Assert.True(await store.CreateAsync(state, default));
        Assert.True(await store.TryUpdateAsync(state.ConfirmMfa().ConfirmEmail(), 0, default));
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.accounts SET email_normalized=N'CHANGED@EXAMPLE.INVALID' WHERE account_id=@account;";
        command.Parameters.AddWithValue("@account", data.AccountA);
        await command.ExecuteNonQueryAsync();
        var service = new AcademicOnboardingService(store, new SqlServerAuthStore(_fixture.ConnectionString), TimeProvider.System);
        Assert.Null((await service.ReconcileAsync(data.AccountA, default))!.ActivatedUtc);
    }

    [Fact]
    public async Task ActivationRequiresCurrentEmailAndMfaAndIsDurable()
    {
        var data = await CustomerAccountTestData.SeedAsync(_fixture);
        var store = new SqlServerAcademicOnboardingStore(_fixture.ConnectionString);
        var service = new AcademicOnboardingService(store, new SqlServerAuthStore(_fixture.ConnectionString), TimeProvider.System);
        var state = AcademicOnboarding.Start(data.AccountA);
        Assert.True(await store.CreateAsync(state, default));
        Assert.Null((await service.ReconcileAsync(data.AccountA, default))!.ActivatedUtc);
        var current = await store.ReadAsync(data.AccountA, default);
        Assert.True(await store.TryUpdateAsync(current!.State.ConfirmMfa(), current.Revision, default));
        var active = await service.ReconcileAsync(data.AccountA, default);
        Assert.NotNull(active!.ActivatedUtc);
        Assert.Equal(active.ActivatedUtc, (await service.ReconcileAsync(data.AccountA, default))!.ActivatedUtc);
        Assert.Null(await service.ReconcileAsync(data.AccountB, default));
    }

    [Fact]
    public async Task AcademicRegistrationAndLedgerAreCreatedAtomicallyAfterMfa()
    {
        var accounts = new SqlServerAuthStore(_fixture.ConnectionString);
        var now = DateTimeOffset.UtcNow;
        var pending = await accounts.CreateAcademicPendingRegistrationAsync("SYNTHETIC@EXAMPLE.INVALID", "synthetic-password-hash",
            now, now.AddMinutes(10), default);
        Assert.NotNull(pending);
        Assert.Null(await accounts.FindByAccountIdAsync(pending.AccountId, default));
        Assert.Null(await new SqlServerAcademicOnboardingStore(_fixture.ConnectionString).ReadAsync(pending.AccountId, default));
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        var enrollment = Guid.NewGuid();
        command.CommandText = "INSERT INTO totp_enrollments(enrollment_id,account_id,registration_id,secret_protected,expires_utc) VALUES(@id,NULL,@registration,@secret,@expires);";
        command.Parameters.AddWithValue("@id", enrollment);
        command.Parameters.AddWithValue("@registration", pending.RegistrationId);
        command.Parameters.AddWithValue("@secret", new byte[] { 1, 2, 3 });
        command.Parameters.AddWithValue("@now", now);
        command.Parameters.AddWithValue("@expires", now.AddMinutes(10));
        await command.ExecuteNonQueryAsync();
        Assert.Equal(pending.AccountId, await accounts.CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 1, Guid.NewGuid(), now, default));
        var ledger = await new SqlServerAcademicOnboardingStore(_fixture.ConnectionString).ReadAsync(pending.AccountId, default);
        Assert.NotNull(ledger);
        Assert.True(ledger.State.Snapshot().MfaConfirmed);
        Assert.Null(ledger.State.ActivatedUtc);
        Assert.Null(await accounts.CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 1, Guid.NewGuid(), now, default));
    }
}
