// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerPasskeyChallengeStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture fixture = new();
    private Guid accountId;
    private SqlServerPasskeyChallengeStore Store() => new(new SqlServerConnectionProvider(fixture.ConnectionString));

    public async Task InitializeAsync()
    {
        await fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(fixture.ConnectionString)).MigrateAsync();
        accountId = await SeedAccountAsync();
    }

    private async Task<Guid> SeedAccountAsync()
    {
        var id = Guid.NewGuid();
        await using var connection = await SqlServerTestConnection.OpenAsync(fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash,email_verified) VALUES(@account,N'Synthetic account',1,@email,N'synthetic-unusable-hash-value',1);";
        command.Parameters.AddWithValue("@account", id);
        command.Parameters.AddWithValue("@email", $"passkey-{id:N}@example.test");
        await command.ExecuteNonQueryAsync();
        return id;
    }

    public Task DisposeAsync() => fixture.DisposeAsync();

    [Fact]
    public async Task Registration_is_bound_to_account_and_purpose_without_consuming_a_mismatch()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = new PasskeyChallenge(Guid.NewGuid(), accountId, PasskeyCeremonyPurpose.Registration,
            "{\"synthetic\":\"options\"}", now.AddMinutes(5));
        Assert.True(await Store().CreateAsync(challenge, CancellationToken.None));
        Assert.Null(await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, Guid.NewGuid(), now, CancellationToken.None));
        Assert.Null(await Store().ConsumeAsync(challenge.ChallengeId, PasskeyCeremonyPurpose.Authentication, null, now, CancellationToken.None));
        Assert.Equal(challenge, await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, accountId, now, CancellationToken.None));
        Assert.Null(await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, accountId, now, CancellationToken.None));
    }

    [Fact]
    public async Task Authentication_is_consumed_once_across_concurrent_store_instances()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = new PasskeyChallenge(Guid.NewGuid(), null, PasskeyCeremonyPurpose.Authentication,
            "synthetic authentication options", now.AddMinutes(5));
        Assert.True(await Store().CreateAsync(challenge, CancellationToken.None));
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Store().ConsumeAsync(
            challenge.ChallengeId, challenge.Purpose, null, now, CancellationToken.None)));
        Assert.Equal(challenge, Assert.Single(results, x => x is not null));
    }

    [Fact]
    public async Task Active_duplicate_is_rejected_and_expiry_is_exclusive()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = new PasskeyChallenge(Guid.NewGuid(), null, PasskeyCeremonyPurpose.Authentication,
            "synthetic options", now.AddMinutes(5));
        Assert.True(await Store().CreateAsync(challenge, CancellationToken.None));
        Assert.False(await Store().CreateAsync(challenge with { StateJson = "replacement must not win" }, CancellationToken.None));
        Assert.Null(await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, null, challenge.ExpiresUtc, CancellationToken.None));
        Assert.Equal(challenge, await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, null, now, CancellationToken.None));
    }

    [Fact]
    public async Task Malformed_or_unbound_challenges_are_rejected()
    {
        var valid = new PasskeyChallenge(Guid.NewGuid(), null, PasskeyCeremonyPurpose.Authentication,
            "synthetic options", DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.False(await Store().CreateAsync(valid with { ChallengeId = Guid.Empty }, CancellationToken.None));
        Assert.False(await Store().CreateAsync(valid with { StateJson = "" }, CancellationToken.None));
        Assert.False(await Store().CreateAsync(valid with { StateJson = new string('x', 64_001) }, CancellationToken.None));
        Assert.False(await Store().CreateAsync(valid with { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(-1) }, CancellationToken.None));
        Assert.False(await Store().CreateAsync(valid with { Purpose = PasskeyCeremonyPurpose.Registration }, CancellationToken.None));
        Assert.False(await Store().CreateAsync(valid with { AccountId = accountId }, CancellationToken.None));
    }

    [Fact]
    public async Task Undefined_purpose_is_rejected_even_if_the_legacy_database_accepts_it()
    {
        var challenge = new PasskeyChallenge(Guid.NewGuid(), null, (PasskeyCeremonyPurpose)3,
            "synthetic undefined purpose", DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.False(await Store().CreateAsync(challenge, CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_is_not_reported_as_success_or_consumption()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = new PasskeyChallenge(Guid.NewGuid(), null, PasskeyCeremonyPurpose.Authentication,
            "synthetic options", now.AddMinutes(5));
        Assert.True(await Store().CreateAsync(challenge, CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store().CreateAsync(challenge with { ChallengeId = Guid.NewGuid() }, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, null, now, cancelled.Token));
        Assert.Equal(challenge, await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, null, now, CancellationToken.None));
    }

    [Fact]
    public async Task Unusable_state_rolls_back_consumption_instead_of_freeing_the_identifier_for_replacement()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = new PasskeyChallenge(Guid.NewGuid(), null, PasskeyCeremonyPurpose.Authentication, " ", now.AddMinutes(5));
        Assert.True(await Store().CreateAsync(challenge, CancellationToken.None));
        Assert.Null(await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, null, now, CancellationToken.None));
        Assert.False(await Store().CreateAsync(challenge with { StateJson = "replacement must not win" }, CancellationToken.None));
        Assert.Null(await Store().ConsumeAsync(challenge.ChallengeId, challenge.Purpose, null, now, CancellationToken.None));
    }

    [Fact]
    public async Task Database_failure_is_sanitized_for_creation_and_consumption()
    {
        var missing = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = "PocketVaultMissingSynthetic_" + Guid.NewGuid().ToString("N")
        };
        var store = new SqlServerPasskeyChallengeStore(new(missing.ConnectionString));
        var now = DateTimeOffset.UtcNow;
        var challenge = new PasskeyChallenge(Guid.NewGuid(), null, PasskeyCeremonyPurpose.Authentication,
            "synthetic options", now.AddMinutes(5));
        var createFailure = await Assert.ThrowsAsync<PasskeyChallengeUnavailableException>(() => store.CreateAsync(challenge, CancellationToken.None));
        var consumeFailure = await Assert.ThrowsAsync<PasskeyChallengeUnavailableException>(() => store.ConsumeAsync(
            challenge.ChallengeId, challenge.Purpose, null, now, CancellationToken.None));
        Assert.Null(createFailure.InnerException);
        Assert.Null(consumeFailure.InnerException);
        Assert.DoesNotContain(missing.InitialCatalog, createFailure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(missing.InitialCatalog, consumeFailure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unconfigured_store_reports_unavailability_without_opening_a_connection()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = new PasskeyChallenge(Guid.NewGuid(), null, PasskeyCeremonyPurpose.Authentication,
            "synthetic options", now.AddMinutes(5));
        foreach (var connection in new[] { "", " " })
        {
            var store = new SqlServerPasskeyChallengeStore(new(connection));
            await Assert.ThrowsAsync<PasskeyChallengeUnavailableException>(() => store.CreateAsync(challenge, CancellationToken.None));
            await Assert.ThrowsAsync<PasskeyChallengeUnavailableException>(() => store.ConsumeAsync(
                challenge.ChallengeId, challenge.Purpose, null, now, CancellationToken.None));
        }
    }
}
