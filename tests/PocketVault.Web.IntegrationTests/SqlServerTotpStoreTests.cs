// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerTotpStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _vaultId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();
    private AuthDbContext Context() => new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(_fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);

    [Fact]
    public async Task Invalid_or_cancelled_enrollment_does_not_change_pending_state()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        await Assert.ThrowsAsync<ArgumentNullException>(() => store.CreateEnrollmentAsync(null, null!, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.CreateEnrollmentAsync(null, [], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.CreateEnrollmentAsync(null, new byte[1025], CancellationToken.None));
        var enrollment = await store.CreateEnrollmentAsync(null, [11], CancellationToken.None);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ConfirmEnrollmentAsync(enrollment,
            new EnrollmentAuthority.Bootstrap(), 100, cancelled.Token));
        Assert.Null(await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), -1, CancellationToken.None));
        Assert.Equal(new byte[] { 11 }, await store.FindEnrollmentSecretAsync(enrollment, new EnrollmentAuthority.Bootstrap(), CancellationToken.None));
        Assert.NotNull(await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None));
        Assert.Equal(TotpAttemptOutcome.Signed, (await store.AttemptLegacyLoginAsync(_ => 101, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Session_enrollment_is_account_scoped_and_wrong_authority_does_not_consume_it()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var bootstrap = await store.CreateEnrollmentAsync(null, [11], CancellationToken.None);
        var account = (await store.ConfirmEnrollmentAsync(bootstrap, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None))!.Value.Session.AccountId;
        // A inscrição com sessão exige a sessão Web viva que a autoriza (token real emitido pelo store de identidade).
        var sessionToken = (await new SqlServerAuthStore(_fixture.ConnectionString).CreateSessionAsync(account, CancellationToken.None))!.Value.Token;
        var enrollment = await store.CreateEnrollmentAsync(account, [22], CancellationToken.None);
        var wrong = new EnrollmentAuthority.Session(Guid.NewGuid(), sessionToken);
        Assert.Null(await store.FindEnrollmentSecretAsync(enrollment, wrong, CancellationToken.None));
        Assert.Null(await store.ConfirmEnrollmentAsync(enrollment, wrong, 101, CancellationToken.None));
        var authority = new EnrollmentAuthority.Session(account, sessionToken);
        Assert.Equal(new byte[] { 22 }, await store.FindEnrollmentSecretAsync(enrollment, authority, CancellationToken.None));
        await using var db = Context();
        await db.Accounts.Where(x => x.AccountId == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AccountStatus.Disabled));
        Assert.Null(await store.ConfirmEnrollmentAsync(enrollment, authority, 101, CancellationToken.None));
        await db.Accounts.Where(x => x.AccountId == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AccountStatus.Active));
        Assert.Equal(account, (await store.ConfirmEnrollmentAsync(enrollment, authority, 101, CancellationToken.None))?.Session.AccountId);
        Assert.Equal(TotpAttemptOutcome.NotEnrolled, (await store.AttemptAccountLoginAsync(account, _ => 102, CancellationToken.None)).Outcome);
        Assert.Equal(TotpAttemptOutcome.Signed, (await store.AttemptLegacyLoginAsync(_ => 102, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Expired_enrollment_is_unusable_and_old_rows_are_purged()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateEnrollmentAsync(null, [11], CancellationToken.None);
        await using var db = Context();
        await db.Enrollments.Where(x => x.EnrollmentId == enrollment).ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresUtc, DateTimeOffset.UnixEpoch));
        Assert.Null(await store.FindEnrollmentSecretAsync(enrollment, new EnrollmentAuthority.Bootstrap(), CancellationToken.None));
        Assert.Null(await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None));
        var fresh = await store.CreateEnrollmentAsync(null, [22], CancellationToken.None);
        Assert.False(await db.Enrollments.AnyAsync(x => x.EnrollmentId == enrollment));
        var times = await db.Enrollments.Where(x => x.EnrollmentId == fresh)
            .Select(x => new { x.ExpiresUtc, Now = DateTimeOffset.UtcNow }).SingleAsync();
        Assert.InRange(times.ExpiresUtc - times.Now, TimeSpan.FromMinutes(9), TotpPolicy.EnrollmentLifetime);
    }

    [Fact]
    public async Task Registration_secret_requires_matching_live_pending_registration()
    {
        var now = DateTimeOffset.UtcNow;
        var auth = new SqlServerAuthStore(_fixture.ConnectionString);
        var pending = await auth.CreatePendingRegistrationAsync(_vaultId, "SYNTHETIC-TOTP@EXAMPLE.TEST",
            new string('x', 40), now, now.AddMinutes(10), CancellationToken.None);
        Assert.NotNull(pending);
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateRegistrationEnrollmentAsync(pending.RegistrationId, [11, 22], CancellationToken.None);
        Assert.Equal(new byte[] { 11, 22 }, await store.FindRegistrationEnrollmentSecretAsync(pending.RegistrationId, enrollment, CancellationToken.None));
        Assert.Null(await store.FindRegistrationEnrollmentSecretAsync(Guid.NewGuid(), enrollment, CancellationToken.None));
        await using var db = Context();
        await db.Registrations.Where(x => x.RegistrationId == pending.RegistrationId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedUtc, (DateTimeOffset?)now));
        Assert.Null(await store.FindRegistrationEnrollmentSecretAsync(pending.RegistrationId, enrollment, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.CreateRegistrationEnrollmentAsync(pending.RegistrationId, [33], CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_bootstrap_confirmations_create_only_one_owner()
    {
        var bootstrap = new EnrollmentAuthority.Bootstrap();
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateEnrollmentAsync(null, [11, 22, 33], CancellationToken.None);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ =>
            new SqlServerTotpStore(_fixture.ConnectionString, _vaultId)
                .ConfirmEnrollmentAsync(enrollment, bootstrap, 100, CancellationToken.None)));
        Assert.Single(results, x => x is not null);
        Assert.False(await store.CanBeginAsync(bootstrap, CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_replays_accept_the_step_once_and_preserve_the_failure_limit()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateEnrollmentAsync(null, [11, 22, 33], CancellationToken.None);
        await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ =>
            new SqlServerTotpStore(_fixture.ConnectionString, _vaultId).AttemptLegacyLoginAsync(_ => 101, CancellationToken.None)));
        Assert.Single(results, x => x.Outcome == TotpAttemptOutcome.Signed);
        Assert.Equal(4, results.Count(x => x.Outcome == TotpAttemptOutcome.Replay));
        Assert.Single(results, x => x.Outcome == TotpAttemptOutcome.LockedNow);
        Assert.Equal(10, results.Count(x => x.Outcome == TotpAttemptOutcome.Locked));
    }

    [Fact]
    public async Task Accepting_a_step_only_advances_the_counter_and_reports_one_row()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateEnrollmentAsync(null, [11, 22, 33], CancellationToken.None);
        var account = (await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None))!.Value.Session.AccountId;
        await using var db = Context();

        Assert.Equal(1, await SqlServerTotpStore.AcceptStepAsync(db, account, 110, CancellationToken.None));
        // Defesa em profundidade: um passo igual ou anterior nunca recua nem repete o contador.
        Assert.Equal(0, await SqlServerTotpStore.AcceptStepAsync(db, account, 110, CancellationToken.None));
        Assert.Equal(0, await SqlServerTotpStore.AcceptStepAsync(db, account, 105, CancellationToken.None));
        Assert.Equal(110, await db.TotpCredentials.Where(x => x.AccountId == account).Select(x => x.LastStep).SingleAsync());
    }

    [Fact]
    public async Task Verifier_failure_clears_its_secret_buffer_and_rolls_back_the_attempt()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateEnrollmentAsync(null, [11, 22, 33], CancellationToken.None);
        await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None);
        byte[]? observed = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AttemptLegacyLoginAsync(buffer =>
        {
            observed = buffer;
            throw new InvalidOperationException("Synthetic verifier failure");
        }, CancellationToken.None));
        Assert.NotNull(observed);
        Assert.All(observed, value => Assert.Equal(0, value));
        Assert.Equal(TotpAttemptOutcome.Signed, (await store.AttemptLegacyLoginAsync(_ => 101, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Bootstrap_enrollment_is_single_use_and_login_counter_prevents_replay_then_locks()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var bootstrap = new EnrollmentAuthority.Bootstrap();
        Assert.True(await store.CanBeginAsync(bootstrap, CancellationToken.None));

        byte[] protectedSecret = [11, 22, 33, 44];
        var enrollmentId = await store.CreateEnrollmentAsync(null, protectedSecret, CancellationToken.None);
        Assert.Equal(protectedSecret, await store.FindEnrollmentSecretAsync(enrollmentId, bootstrap, CancellationToken.None));
        var session = await store.ConfirmEnrollmentAsync(enrollmentId, bootstrap, 100, CancellationToken.None);

        Assert.NotNull(session);
        var accountId = session.Value.Session.AccountId;
        Assert.Null(await store.ConfirmEnrollmentAsync(enrollmentId, bootstrap, 100, CancellationToken.None));
        Assert.False(await store.CanBeginAsync(bootstrap, CancellationToken.None));
        Assert.Equal(TotpAttemptOutcome.Signed,
            (await store.AttemptLegacyLoginAsync(_ => 101, CancellationToken.None)).Outcome);
        Assert.Equal(TotpAttemptOutcome.Replay,
            (await store.AttemptLegacyLoginAsync(_ => 101, CancellationToken.None)).Outcome);

        TotpAttempt? last = null;
        for (var attempt = 0; attempt < TotpPolicy.MaximumFailures - 1; attempt++)
            last = await store.AttemptLegacyLoginAsync(_ => null, CancellationToken.None);
        Assert.Equal(TotpAttemptOutcome.LockedNow, last?.Outcome);
        Assert.Equal(TotpAttemptOutcome.Locked,
            (await store.AttemptLegacyLoginAsync(_ => 102, CancellationToken.None)).Outcome);

        await using var db = Context();
        Assert.Equal(protectedSecret, await db.TotpCredentials.Where(x => x.AccountId == accountId)
            .Select(x => x.SecretProtected).SingleAsync());
    }
    [Fact]
    public async Task Anonymous_legacy_attempts_never_reach_an_initial_vault_owner_that_has_a_password()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateEnrollmentAsync(null, [11, 22, 33], CancellationToken.None);
        var account = (await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None))!.Value.Session.AccountId;
        await using (var db = Context())
            await db.Accounts.Where(x => x.AccountId == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.PasswordHash, "synthetic-hash").SetProperty(x => x.EmailNormalized, "SYNTHETIC@EXAMPLE.TEST"));

        for (var attempt = 0; attempt < TotpPolicy.MaximumFailures + 2; attempt++)
            Assert.Equal(TotpAttemptOutcome.NotEnrolled, (await store.AttemptLegacyLoginAsync(_ => null, CancellationToken.None)).Outcome);
        await using (var db = Context())
            Assert.Equal(0, await db.TotpCredentials.Where(x => x.AccountId == account).Select(x => x.FailedAttempts).SingleAsync());
        Assert.Equal(TotpAttemptOutcome.Signed, (await store.AttemptSessionAccountLoginAsync(account, _ => 101, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task A_step_accepted_concurrently_is_treated_as_a_replay_and_the_attempt_is_rolled_back()
    {
        var store = new SqlServerTotpStore(_fixture.ConnectionString, _vaultId);
        var enrollment = await store.CreateEnrollmentAsync(null, [11, 22, 33], CancellationToken.None);
        var account = (await store.ConfirmEnrollmentAsync(enrollment, new EnrollmentAuthority.Bootstrap(), 100, CancellationToken.None))!.Value.Session.AccountId;
        // Entre a leitura do contador (100) e a aceitação do passo 101, o contador é avançado para 500 na mesma transação.
        var interceptor = new AdvanceStepBeforeAcceptInterceptor(@"last_step\]\s*=\s*@", "UPDATE dbo.totp_credentials SET last_step=500;");
        store.ConfigureContext = options => options.AddInterceptors(interceptor);

        var attempt = await store.AttemptLegacyLoginAsync(_ => 101, CancellationToken.None);

        Assert.True(interceptor.Fired);
        Assert.Equal(TotpAttemptOutcome.Replay, attempt.Outcome);
        Assert.Null(attempt.AccountId);
        // Sem commit: o avanço simulado e a aceitação foram revertidos e a conta continua no passo original.
        await using var db = Context();
        Assert.Equal(100, await db.TotpCredentials.Where(x => x.AccountId == account).Select(x => x.LastStep).SingleAsync());
        store.ConfigureContext = null;
        Assert.Equal(TotpAttemptOutcome.Signed, (await store.AttemptLegacyLoginAsync(_ => 101, CancellationToken.None)).Outcome);
    }
}
