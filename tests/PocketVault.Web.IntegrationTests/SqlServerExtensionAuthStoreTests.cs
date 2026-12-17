// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerExtensionAuthStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _vaultId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using var db = Context();
        // A extensão só autoriza contas com prova duradoura do email atual: o cenário sintético já a tem.
        db.Accounts.Add(new AccountRow { AccountId = _accountId, DisplayName = "Synthetic extension owner", Status = AccountStatus.Active,
            EmailNormalized = "SYNTHETIC@EXAMPLE.INVALID", PasswordHash = "synthetic-password-hash", EmailVerified = true });
        db.Vaults.Add(new VaultRootRow { VaultId = _vaultId });
        db.Memberships.Add(new VaultMembershipRow { AccountId = _accountId, VaultId = _vaultId, Role = VaultRole.Owner });
        await db.SaveChangesAsync();
        db.EmailProofs.Add(new AccountEmailProofRow { AccountId = _accountId, EmailNormalized = "SYNTHETIC@EXAMPLE.INVALID",
            VerificationEventId = Guid.NewGuid(), Method = "verify", ConfirmedUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();
    private SqlServerExtensionAuthStore Store() => new(_fixture.ConnectionString);
    private AuthDbContext Context() => new(new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(_fixture.ConnectionString).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
    private static ExtensionAuthorizationRequest Request() => new("synthetic-client", "https://extension.example/callback",
        "synthetic-state", "synthetic-verifier-hash", "vault.read");
    private async Task<Guid> AuthenticateAsync(SqlServerExtensionAuthStore store)
    {
        var id = await store.StartTransactionAsync(Request(), TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.True(await store.AuthenticateTransactionAsync(id, _accountId, CancellationToken.None));
        return id;
    }
    private async Task<ExtensionCode> ConsentAsync(SqlServerExtensionAuthStore store)
    {
        var id = await AuthenticateAsync(store);
        var result = await store.CompleteConsentAsync(id, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.True(result.Success);
        Assert.NotNull(result.Code);
        return result.Code;
    }

    [Fact]
    public async Task Entry_write_grant_round_trips_and_all_scope_checks_reject_noncanonical_values()
    {
        var store = Store();
        var request = Request() with { Scope = ExtensionAuthOptions.EntryWriteScope };
        var transaction = await store.StartTransactionAsync(request, TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.True(await store.AuthenticateTransactionAsync(transaction, _accountId, CancellationToken.None));
        var consent = await store.CompleteConsentAsync(transaction, true, request.Scope, TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.NotNull(consent.Code);
        var token = await store.ExchangeCodeAsync(consent.Code.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.NotNull(token);
        Assert.Equal(request.Scope, (await store.ResolveTokenAsync(token.Token, CancellationToken.None))!.Scope);
        await using var db = Context();
        foreach (var invalid in new[] { "vault.read ", "VAULT.READ", "vault.read vault.entries.write " })
        {
            var grantError = await Assert.ThrowsAsync<SqlException>(() => db.ExtensionGrants
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Scope, invalid)));
            Assert.Equal(547, grantError.Number);
            var transactionError = await Assert.ThrowsAsync<SqlException>(() => db.ExtensionTransactions
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Scope, invalid)));
            Assert.Equal(547, transactionError.Number);
            var codeError = await Assert.ThrowsAsync<SqlException>(() => db.ExtensionCodes
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Scope, invalid)));
            Assert.Equal(547, codeError.Number);
        }
    }

    [Fact]
    public async Task Rotating_grant_generation_invalidates_both_access_tokens_and_pending_codes()
    {
        var store = Store();
        var request = Request();
        var firstCode = await ConsentAsync(store);
        var token = await store.ExchangeCodeAsync(firstCode.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None);
        Assert.NotNull(token);
        var pending = await store.IssueCodeAsync(await AuthenticateAsync(store), TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.NotNull(pending);
        var grant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        await using var db = Context();
        var generation = Guid.NewGuid();
        await db.ExtensionGrants.Where(x => x.GrantId == grant.GrantId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Incarnation, generation));
        Assert.True(await store.ResolveTokenAsync(token.Token, CancellationToken.None) is null);
        var stale = await store.ExchangeCodeAsync(pending.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None);
        Assert.True(stale is null, "A code from an earlier grant generation must be refused.");
    }

    [Fact]
    public async Task Concurrent_consents_share_one_active_grant_and_keep_each_code_single_use()
    {
        var store = Store();
        var ids = new List<Guid>();
        for (var i = 0; i < 16; i++) ids.Add(await AuthenticateAsync(store));
        var results = await Task.WhenAll(ids.Select(id => store.CompleteConsentAsync(id, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None)));
        Assert.All(results, result => Assert.True(result.Success && result.Code is not null));
        Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        await using var db = Context();
        Assert.Equal(16, await db.ExtensionCodes.CountAsync());
    }

    [Fact]
    public async Task Concurrent_consents_for_two_accounts_keep_their_grants_separate()
    {
        var other = Guid.NewGuid();
        await using var db = Context();
        db.Accounts.Add(new AccountRow { AccountId = other, DisplayName = "Synthetic concurrent account", Status = AccountStatus.Active,
            EmailNormalized = "SECOND-"+other.ToString("N")+"@EXAMPLE.INVALID", PasswordHash = "synthetic-password-hash", EmailVerified = true });
        await db.SaveChangesAsync();
        db.EmailProofs.Add(new AccountEmailProofRow { AccountId = other, EmailNormalized = "SECOND-"+other.ToString("N")+"@EXAMPLE.INVALID",
            VerificationEventId = Guid.NewGuid(), Method = "verify", ConfirmedUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var store = Store();
        var ids = new List<Guid>();
        for (var i = 0; i < 32; i++)
        {
            var id = await store.StartTransactionAsync(Request(), TimeSpan.FromMinutes(5), CancellationToken.None);
            Assert.True(await store.AuthenticateTransactionAsync(id, i % 2 == 0 ? _accountId : other, CancellationToken.None));
            ids.Add(id);
        }
        var results = await Task.WhenAll(ids.Select(id => store.CompleteConsentAsync(id, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None)));
        Assert.All(results, result => Assert.True(result.Success && result.Code is not null));
        Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        Assert.Single(await store.ListGrantsAsync(other, CancellationToken.None));
        Assert.Equal(32, await db.ExtensionCodes.CountAsync());
    }

    [Fact]
    public async Task Stored_code_and_token_are_digests_and_response_expiry_matches_storage()
    {
        var store = Store();
        var code = await ConsentAsync(store);
        await using var db = Context();
        var storedCode = await db.ExtensionCodes.Select(x => new { x.CodeHash, x.ExpiresUtc }).SingleAsync();
        AssertDigest(code.Code, storedCode.CodeHash);
        Assert.Equal(storedCode.ExpiresUtc, code.ExpiresUtc);
        var request = Request();
        var token = await store.ExchangeCodeAsync(code.Code, request.ClientId, request.RedirectUri, request.Challenge,
            TimeSpan.FromMinutes(10), CancellationToken.None);
        Assert.NotNull(token);
        var storedToken = await db.ExtensionTokens.Select(x => new { x.TokenHash, x.ExpiresUtc, x.CreatedUtc }).SingleAsync();
        AssertDigest(token.Token, storedToken.TokenHash);
        Assert.Equal(storedToken.ExpiresUtc, token.ExpiresUtc);
        Assert.Equal(TimeSpan.FromMinutes(10), storedToken.ExpiresUtc - storedToken.CreatedUtc);
    }

    [Fact]
    public async Task Token_resolution_rechecks_account_status_generation_expiry_and_revocation()
    {
        var store = Store();
        var code = await ConsentAsync(store);
        var request = Request();
        var token = await store.ExchangeCodeAsync(code.Code, request.ClientId, request.RedirectUri, request.Challenge,
            TimeSpan.FromMinutes(10), CancellationToken.None);
        Assert.NotNull(token);
        Assert.NotNull(await store.ResolveTokenAsync(token.Token, CancellationToken.None));
        await using var db = Context();
        await db.Accounts.Where(x => x.AccountId == _accountId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AccountStatus.Disabled));
        Assert.True(await store.ResolveTokenAsync(token.Token, CancellationToken.None) is null);
        await db.Accounts.Where(x => x.AccountId == _accountId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, AccountStatus.Active));
        Assert.NotNull(await store.ResolveTokenAsync(token.Token, CancellationToken.None));
        Assert.NotNull(await store.ResolveTokenAsync(token.Token, CancellationToken.None));
        // Expira pelo relógio do servidor SQL (DATEADD), sem esperar tempo real: a resolução em cache quente tem de o notar.
        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.extension_access_tokens SET created_utc=DATEADD(hour,-2,SYSDATETIMEOFFSET()),expires_utc=DATEADD(second,-1,SYSDATETIMEOFFSET());");
        Assert.True(await store.ResolveTokenAsync(token.Token, CancellationToken.None) is null);
        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.extension_access_tokens SET created_utc=SYSDATETIMEOFFSET(),expires_utc=DATEADD(minute,10,SYSDATETIMEOFFSET());");
        await store.RevokeTokenAsync(token.Token, CancellationToken.None);
        Assert.True(await store.ResolveTokenAsync(token.Token, CancellationToken.None) is null);
    }

    [Fact]
    public async Task Cancelled_exchange_rolls_back_code_consumption_and_the_same_store_can_retry()
    {
        var store = Store();
        var request = Request();
        var code = await ConsentAsync(store);
        var grant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await db.ExtensionGrants.Where(x => x.GrantId == grant.GrantId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedUtc, x => x.RevokedUtc));
        using var cancellation = new CancellationTokenSource();
        var pending = store.ExchangeCodeAsync(code.Code, request.ClientId, request.RedirectUri, request.Challenge,
            TimeSpan.FromMinutes(10), cancellation.Token);
        await Task.Delay(200);
        Assert.False(pending.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        await transaction.RollbackAsync();
        Assert.Null(await db.ExtensionCodes.Select(x => x.ConsumedUtc).SingleAsync());
        Assert.NotNull(await store.ExchangeCodeAsync(code.Code, request.ClientId, request.RedirectUri, request.Challenge,
            TimeSpan.FromMinutes(10), CancellationToken.None));
        Assert.Equal(1, await db.ExtensionTokens.CountAsync());
    }

    [Fact]
    public async Task One_store_resolves_concurrent_accounts_without_sharing_grants_or_sessions()
    {
        var otherAccount = Guid.NewGuid();
        await using var db = Context();
        db.Accounts.Add(new AccountRow { AccountId = otherAccount, DisplayName = "Synthetic second account", Status = AccountStatus.Active,
            EmailNormalized = "SECOND-"+otherAccount.ToString("N")+"@EXAMPLE.INVALID", PasswordHash = "synthetic-password-hash", EmailVerified = true });
        await db.SaveChangesAsync();
        db.EmailProofs.Add(new AccountEmailProofRow { AccountId = otherAccount, EmailNormalized = "SECOND-"+otherAccount.ToString("N")+"@EXAMPLE.INVALID",
            VerificationEventId = Guid.NewGuid(), Method = "verify", ConfirmedUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var store = Store();
        var request = Request();
        var first = await ConsentAsync(store);
        var id = await store.StartTransactionAsync(request, TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.True(await store.AuthenticateTransactionAsync(id, otherAccount, CancellationToken.None));
        var second = await store.CompleteConsentAsync(id, true, request.Scope, TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.NotNull(second.Code);
        var a = await store.ExchangeCodeAsync(first.Code, request.ClientId, request.RedirectUri, request.Challenge,
            TimeSpan.FromMinutes(10), CancellationToken.None);
        var b = await store.ExchangeCodeAsync(second.Code.Code, request.ClientId, request.RedirectUri, request.Challenge,
            TimeSpan.FromMinutes(10), CancellationToken.None);
        Assert.NotNull(a);
        Assert.NotNull(b);
        await Task.WhenAll(Enumerable.Range(0, 32).Select(async i =>
        {
            var result = await store.ResolveTokenAsync(i % 2 == 0 ? a.Token : b.Token, CancellationToken.None);
            Assert.NotNull(result);
            Assert.Equal(i % 2 == 0 ? _accountId : otherAccount, result.AccountId);
        }));
        var grant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        Assert.False(await store.RevokeGrantAsync(grant.GrantId, otherAccount, CancellationToken.None));
        Assert.True(await store.RevokeGrantAsync(grant.GrantId, _accountId, CancellationToken.None));
        Assert.True(await store.ResolveTokenAsync(a.Token, CancellationToken.None) is null);
        Assert.NotNull(await store.ResolveTokenAsync(b.Token, CancellationToken.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("synthetic-invalid")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    public async Task Malformed_tokens_and_codes_are_rejected_without_opening_storage(string? value)
    {
        var store = new SqlServerExtensionAuthStore("invalid connection string");
        Assert.True(await store.ResolveTokenAsync(value!, CancellationToken.None) is null);
        await store.RevokeTokenAsync(value!, CancellationToken.None);
        Assert.True(await store.ExchangeCodeAsync(value!, "synthetic", "https://example.test/", "synthetic",
            TimeSpan.FromMinutes(1), CancellationToken.None) is null);
    }

    private static void AssertDigest(string value, byte[] stored)
    {
        var raw = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + "=");
        var hash = SHA256.HashData(raw);
        try { Assert.True(CryptographicOperations.FixedTimeEquals(hash, stored)); }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(hash); CryptographicOperations.ZeroMemory(stored); }
    }

    [Fact]
    public async Task Incorrect_client_redirect_or_pkce_does_not_consume_the_code()
    {
        var store = Store();
        var code = await ConsentAsync(store);
        var request = Request();
        Assert.True(await store.ExchangeCodeAsync(code.Code, "synthetic-other-client", request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None) is null);
        Assert.True(await store.ExchangeCodeAsync(code.Code, request.ClientId, "https://other.example/callback",
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None) is null);
        Assert.True(await store.ExchangeCodeAsync(code.Code, request.ClientId, request.RedirectUri,
            "synthetic-wrong-verifier", TimeSpan.FromMinutes(10), CancellationToken.None) is null);
        Assert.NotNull(await store.ExchangeCodeAsync(code.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_code_exchange_has_one_winner_across_store_instances()
    {
        var code = await ConsentAsync(Store());
        var request = Request();
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Store().ExchangeCodeAsync(code.Code,
            request.ClientId, request.RedirectUri, request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None)));
        Assert.Single(results, result => result is not null);
    }

    [Fact]
    public async Task Declining_consent_consumes_the_transaction_without_creating_a_grant()
    {
        var store = Store();
        var id = await AuthenticateAsync(store);
        var result = await store.CompleteConsentAsync(id, false, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.True(result.Success);
        Assert.Null(result.Code);
        Assert.Null(await store.GetTransactionAsync(id, CancellationToken.None));
        Assert.Empty(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        Assert.False((await store.CompleteConsentAsync(id, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None)).Success);
    }

    [Fact]
    public async Task Scope_mismatch_and_missing_grant_leave_transaction_available_for_valid_consent()
    {
        var store = Store();
        var id = await AuthenticateAsync(store);
        Assert.True(await store.IssueCodeAsync(id, TimeSpan.FromMinutes(2), CancellationToken.None) is null);
        Assert.False((await store.CompleteConsentAsync(id, true, "vault.write", TimeSpan.FromMinutes(2), CancellationToken.None)).Success);
        Assert.NotNull(await store.GetTransactionAsync(id, CancellationToken.None));
        Assert.NotNull((await store.CompleteConsentAsync(id, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None)).Code);
    }

    [Fact]
    public async Task Management_transaction_is_bound_to_account_grant_and_single_use()
    {
        var store = Store();
        await ConsentAsync(store);
        var grant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        Assert.Equal(Guid.Empty, await store.StartManagementTransactionAsync(Guid.NewGuid(), grant.GrantId, TimeSpan.FromMinutes(5), CancellationToken.None));
        var id = await store.StartManagementTransactionAsync(_accountId, grant.GrantId, TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.NotEqual(Guid.Empty, id);
        Assert.False(await store.ConsumeManagementTransactionAsync(id, Guid.NewGuid(), grant.GrantId, CancellationToken.None));
        Assert.False(await store.ConsumeManagementTransactionAsync(id, _accountId, Guid.NewGuid(), CancellationToken.None));
        Assert.True(await store.ConsumeManagementTransactionAsync(id, _accountId, grant.GrantId, CancellationToken.None));
        Assert.False(await store.ConsumeManagementTransactionAsync(id, _accountId, grant.GrantId, CancellationToken.None));
    }

    [Fact]
    public async Task Reconsenting_does_not_restore_old_codes_or_tokens()
    {
        var store = Store();
        var request = Request();
        var firstCode = await ConsentAsync(store);
        var oldToken = await store.ExchangeCodeAsync(firstCode.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None);
        Assert.NotNull(oldToken);
        var pendingId = await AuthenticateAsync(store);
        var pendingCode = await store.IssueCodeAsync(pendingId, TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.NotNull(pendingCode);
        var oldGrant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        Assert.True(await store.RevokeGrantAsync(oldGrant.GrantId, _accountId, CancellationToken.None));
        var newCode = await ConsentAsync(store);
        var newGrant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));
        Assert.NotEqual(oldGrant.GrantId, newGrant.GrantId);
        Assert.Null(await store.ResolveTokenAsync(oldToken.Token, CancellationToken.None));
        Assert.True(await store.ExchangeCodeAsync(pendingCode.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None) is null);
        Assert.NotNull(await store.ExchangeCodeAsync(newCode.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None));
    }

    [Fact]
    public async Task Authorization_code_is_single_use_and_revoking_grant_invalidates_access_token()
    {
        var store = new SqlServerExtensionAuthStore(_fixture.ConnectionString);
        var request = new ExtensionAuthorizationRequest("synthetic-client", "https://extension.example/callback", "synthetic-state", "synthetic-verifier-hash", "vault.read");
        var transactionId = await store.StartTransactionAsync(request, TimeSpan.FromMinutes(5), CancellationToken.None);
        var pending = await store.GetTransactionAsync(transactionId, CancellationToken.None);
        Assert.NotNull(pending);
        Assert.True(pending.ConsentRequired);
        Assert.True(await store.AuthenticateTransactionAsync(transactionId, _accountId, CancellationToken.None));

        var consent = await store.CompleteConsentAsync(transactionId, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.True(consent.Success);
        Assert.NotNull(consent.Code);
        var exchanged = await store.ExchangeCodeAsync(consent.Code.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None);
        Assert.NotNull(exchanged);
        Assert.True(await store.ExchangeCodeAsync(consent.Code.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None) is null);
        Assert.Equal(_accountId, (await store.ResolveTokenAsync(exchanged.Token, CancellationToken.None))?.AccountId);

        var grant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));

        var pendingRequest = request with { State = "synthetic-pending-state" };
        var pendingTransaction = await store.StartTransactionAsync(pendingRequest, TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.True(await store.AuthenticateTransactionAsync(pendingTransaction, _accountId, CancellationToken.None));
        var pendingCode = await store.IssueCodeAsync(pendingTransaction, TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.NotNull(pendingCode);
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM account_email_proofs WHERE account_id=@account;";
            command.Parameters.AddWithValue("@account", _accountId);
            await command.ExecuteNonQueryAsync();
        }
        Assert.Null(await store.ResolveTokenAsync(exchanged.Token, CancellationToken.None));
        Assert.Null(await store.ExchangeCodeAsync(pendingCode.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None));
        var newTransaction = await store.StartTransactionAsync(request with { State = "synthetic-no-proof-state" },
            TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.False(await store.AuthenticateTransactionAsync(newTransaction, _accountId, CancellationToken.None));

        Assert.True(await store.RevokeGrantAsync(grant.GrantId, _accountId, CancellationToken.None));
        Assert.Null(await store.ResolveTokenAsync(exchanged.Token, CancellationToken.None));
    }
    [Fact]
    public async Task Exchanging_a_code_survives_a_deadlock_with_a_concurrent_grant_revocation()
    {
        // A revogação bloqueia grant -> códigos; a troca bloqueia código -> grant. Provoca-se o ciclo à mão:
        // T1 (prioridade alta, escolhida como sobrevivente) reserva o grant e só depois toca no código que a troca já reservou.
        var store = Store();
        var request = Request();
        var code = await ConsentAsync(store);
        var grant = Assert.Single(await store.ListGrantsAsync(_accountId, CancellationToken.None));

        await using var revoker = new SqlConnection(_fixture.ConnectionString);
        await revoker.OpenAsync();
        await using var transaction = (SqlTransaction)await revoker.BeginTransactionAsync(IsolationLevel.Serializable);
        async Task<object?> ScalarAsync(string sql)
        {
            await using var command = new SqlCommand(sql, revoker, transaction);
            command.Parameters.AddWithValue("@grant", grant.GrantId);
            return await command.ExecuteScalarAsync();
        }
        var spid = Convert.ToInt32(await ScalarAsync("SET DEADLOCK_PRIORITY HIGH; SELECT @@SPID;"));
        await ScalarAsync("UPDATE extension_grants SET revoked_utc = SYSDATETIMEOFFSET() WHERE grant_id = @grant;");

        var exchange = Task.Run(() => store.ExchangeCodeAsync(code.Code, request.ClientId, request.RedirectUri,
            request.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None));
        await WaitUntilBlockedByAsync(spid);
        // Fecha o ciclo: a troca segura o código e espera pelo grant; T1 segura o grant e pede o código.
        await ScalarAsync("UPDATE extension_authorization_codes SET consumed_utc = SYSDATETIMEOFFSET() WHERE grant_id = @grant AND consumed_utc IS NULL;");
        await transaction.CommitAsync();

        // Sem repetição a troca terminava com SqlException 1205; com ela, o grant revogado recusa a troca.
        Assert.Null(await exchange.WaitAsync(TimeSpan.FromSeconds(30)));
        await using var db = Context();
        Assert.Equal(0, await db.ExtensionTokens.CountAsync());
    }

    private async Task WaitUntilBlockedByAsync(int blockingSpid)
    {
        await using var observer = new SqlConnection(_fixture.ConnectionString);
        await observer.OpenAsync();
        for (var attempt = 0; attempt < 300; attempt++)
        {
            await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @spid", observer);
            command.Parameters.AddWithValue("@spid", blockingSpid);
            if (Convert.ToInt32(await command.ExecuteScalarAsync()) > 0) return;
            await Task.Delay(50);
        }
        throw new TimeoutException("The exchange never blocked on the revoking transaction.");
    }
}
