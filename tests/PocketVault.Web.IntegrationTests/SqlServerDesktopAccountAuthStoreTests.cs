// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.DataProtection;
using PocketVault.Core.Accounts;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;
using Microsoft.Data.SqlClient;
using System.Security.Cryptography;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerDesktopAccountAuthStoreTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly Guid _accountId = Guid.NewGuid();
    private string _webSessionToken = null!;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts(account_id,display_name,status,email_normalized,password_hash) VALUES(@account,N'synthetic-account',1,N'SYNTHETIC@EXAMPLE.INVALID',N'synthetic-password-hash');";
        command.Parameters.AddWithValue("@account", _accountId);
        await command.ExecuteNonQueryAsync();
        await using var verified = connection.CreateCommand();
        verified.CommandText = "UPDATE accounts SET email_verified=1 WHERE account_id=@account; INSERT INTO account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc) VALUES(@account,N'SYNTHETIC@EXAMPLE.INVALID',@event,'verify',SYSDATETIMEOFFSET());";
        verified.Parameters.AddWithValue("@account", _accountId);
        verified.Parameters.AddWithValue("@event", Guid.NewGuid());
        await verified.ExecuteNonQueryAsync();
        _webSessionToken = (await new SqlServerAuthStore(_fixture.ConnectionString)
            .CreateSessionAsync(_accountId, CancellationToken.None))!.Value.Token;
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Desktop_authorization_store_rejects_missing_web_session_token()
    {
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('m', 43),
            DesktopAccountProtocol.CreateChallenge(new string('v', 43)), Guid.NewGuid(), "Synthetic invalid session");
        var store = new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString);

        Assert.False(await store.IssueCodeAsync(_accountId, null!, request, RandomNumberGenerator.GetBytes(32),
            TimeSpan.FromMinutes(1), CancellationToken.None));
    }

    [Fact]
    public async Task Desktop_authorization_already_in_flight_cannot_issue_after_email_change_revokes_its_session()
    {
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('m', 43),
            DesktopAccountProtocol.CreateChallenge(new string('v', 43)), Guid.NewGuid(), "Synthetic in-flight authorization");
        var enteredStore = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueStore = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var innerStore = new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString);
        var service = new DesktopAccountAuthService(new GatedDesktopAccountAuthStore(innerStore, enteredStore, continueStore));
        var issue = service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None);
        await enteredStore.Task.WaitAsync(TimeSpan.FromSeconds(10));

        try
        {
            var now = DateTimeOffset.UtcNow;
            var tokenHash = SHA256.HashData("synthetic-email-change-token"u8.ToArray());
            var emailStore = new SqlServerAuthStore(_fixture.ConnectionString,
                new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider()));
            var newEmail = AccountEmail.Normalize("new-address@example.invalid")!;
            var message = new TransactionalEmail(newEmail, "Synthetic email change", "Synthetic message", "<p>Synthetic message</p>");
            Assert.True(await emailStore.CreateTokenAsync(_accountId, "change-email", newEmail, tokenHash, now,
                now.AddMinutes(30), CancellationToken.None, message,
                expectedEmail: "SYNTHETIC@EXAMPLE.INVALID", expectedPasswordHash: "synthetic-password-hash"));
            Assert.True(await emailStore.ApplyEmailTokenAsync(tokenHash, "change-email", null, null,
                now.AddSeconds(1), CancellationToken.None));
            Assert.Null(await emailStore.ResolveSessionAsync(_webSessionToken, CancellationToken.None));
        }
        finally
        {
            continueStore.TrySetResult(true);
        }

        Assert.Null(await issue);
    }

    [Fact]
    public async Task Authorization_code_is_single_use_and_device_token_is_revocable()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('s', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic test device");

        var code = await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None);
        Assert.NotNull(code);
        Assert.Null(await service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, new string('x', 43),
            verifier, deviceId, CancellationToken.None));
        Assert.Null(await service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, request.State,
            new string('w', 43), deviceId, CancellationToken.None));
        var exchanged = await service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, request.State,
            verifier, deviceId, CancellationToken.None);
        Assert.NotNull(exchanged);
        Assert.Equal(_accountId, exchanged.Session.AccountId);
        Assert.Equal(deviceId, (await service.ResolveTokenAsync(exchanged.Value, CancellationToken.None))?.DeviceId);
        Assert.Null(await service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, request.State,
            verifier, deviceId, CancellationToken.None));

        Assert.False(await service.RevokeDeviceAsync(Guid.NewGuid(), deviceId, CancellationToken.None));
        Assert.Equal(deviceId, (await service.ResolveTokenAsync(exchanged.Value, CancellationToken.None))?.DeviceId);

        var syncTokenHash1 = RandomNumberGenerator.GetBytes(32);
        var syncTokenHash2 = RandomNumberGenerator.GetBytes(32);
        try
        {
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = @"
DECLARE @vault1 uniqueidentifier=NEWID(),@vault2 uniqueidentifier=NEWID();
INSERT INTO vaults(vault_id) VALUES(@vault1),(@vault2);
INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault1,1),(@account,@vault2,1);
INSERT INTO desktop_clients(client_id,account_id,vault_id,display_name,token_hash,created_utc,expires_utc,account_device_id)
VALUES(NEWID(),@account,@vault1,N'Synthetic device',@hash1,SYSDATETIMEOFFSET(),DATEADD(day,90,SYSDATETIMEOFFSET()),@device),
      (NEWID(),@account,@vault2,N'Synthetic device',@hash2,SYSDATETIMEOFFSET(),DATEADD(day,90,SYSDATETIMEOFFSET()),@device);";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@device", deviceId);
            command.Parameters.Add("@hash1", System.Data.SqlDbType.VarBinary, 32).Value = syncTokenHash1;
            command.Parameters.Add("@hash2", System.Data.SqlDbType.VarBinary, 32).Value = syncTokenHash2;
            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(syncTokenHash1);
            CryptographicOperations.ZeroMemory(syncTokenHash2);
        }

        Assert.True(await service.RevokeDeviceAsync(_accountId, deviceId, CancellationToken.None));
        Assert.Null(await service.ResolveTokenAsync(exchanged.Value, CancellationToken.None));
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT COUNT(*) FROM desktop_clients WHERE account_id=@account AND account_device_id=@device AND revoked_utc IS NOT NULL;";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@device", deviceId);
            Assert.Equal(2, Convert.ToInt32(await command.ExecuteScalarAsync()));
        }
        Assert.False(await service.RevokeDeviceAsync(_accountId, Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Expired_authorization_code_cannot_be_exchanged()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('s', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic test device");
        var code = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
        var raw = Convert.FromBase64String(code.Replace('-', '+').Replace('_', '/') + "=");
        var hash = SHA256.HashData(raw);
        CryptographicOperations.ZeroMemory(raw);
        try
        {
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE desktop_account_authorization_codes SET created_utc=DATEADD(second,-600,SYSDATETIMEOFFSET()),expires_utc=DATEADD(second,-480,SYSDATETIMEOFFSET()) WHERE code_hash=@hash;";
            command.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = hash;
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }
        finally { CryptographicOperations.ZeroMemory(hash); }

        Assert.Null(await service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, request.State,
            verifier, deviceId, CancellationToken.None));
    }

    [Fact]
    public async Task Revoking_a_device_invalidates_authorization_codes_issued_before_revocation()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('s', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic test device");

        var firstCode = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
        var firstSession = await service.ExchangeCodeAsync(firstCode, request.ClientId, request.RedirectUri, request.State,
            verifier, deviceId, CancellationToken.None);
        Assert.True(firstSession is not null, "Initial synthetic authorization did not create a session.");
        var pendingCode = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));

        Assert.True(await service.RevokeDeviceAsync(_accountId, deviceId, CancellationToken.None));

        var redeemedAfterRevocation = await service.ExchangeCodeAsync(pendingCode, request.ClientId, request.RedirectUri, request.State,
            verifier, deviceId, CancellationToken.None);
        Assert.True(redeemedAfterRevocation is null, "A revoked device's pending authorization code was redeemed.");
    }

    [Fact]
    public async Task Revoking_one_synthetic_device_keeps_another_devices_account_session_active()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var verifier = new string('v', 43);
        var firstDeviceId = Guid.NewGuid();
        var secondDeviceId = Guid.NewGuid();

        async Task<DesktopAccountToken> LinkDeviceAsync(Guid deviceId, char stateCharacter)
        {
            var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
                "http://127.0.0.1:49152/oauth/callback", new string(stateCharacter, 43),
                DesktopAccountProtocol.CreateChallenge(verifier), deviceId, "Synthetic device");
            var code = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
            var token = await service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, request.State,
                verifier, deviceId, CancellationToken.None);
            return Assert.IsType<DesktopAccountToken>(token);
        }

        var first = await LinkDeviceAsync(firstDeviceId, 's');
        var second = await LinkDeviceAsync(secondDeviceId, 't');
        Assert.True(await service.RevokeDeviceAsync(_accountId, firstDeviceId, CancellationToken.None));
        Assert.True(await service.RevokeDeviceAsync(_accountId, firstDeviceId, CancellationToken.None),
            "Repeating device revocation should remain successful and idempotent.");

        Assert.True(await service.ResolveTokenAsync(first.Value, CancellationToken.None) is null,
            "The revoked synthetic device token remained active.");
        var secondSession = await service.ResolveTokenAsync(second.Value, CancellationToken.None);
        Assert.True(secondSession?.DeviceId == secondDeviceId,
            "Revoking one synthetic device affected the other device's session.");
    }

    [Fact]
    public async Task Sync_client_cannot_be_associated_with_another_accounts_device()
    {
        var otherAccountId = Guid.NewGuid();
        var otherVaultId = Guid.NewGuid();
        var deviceId = Guid.NewGuid();
        var tokenHash = RandomNumberGenerator.GetBytes(32);
        try
        {
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = @"
INSERT INTO accounts(account_id,display_name,status) VALUES(@otherAccount,N'synthetic-other-account',1);
INSERT INTO vaults(vault_id) VALUES(@vault);
INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@otherAccount,@vault,1);
INSERT INTO desktop_account_devices(account_id,device_id,device_name,token_hash,created_utc,expires_utc)
VALUES(@account,@device,N'Synthetic device',@hash,SYSDATETIMEOFFSET(),DATEADD(day,30,SYSDATETIMEOFFSET()));";
            command.Parameters.AddWithValue("@otherAccount", otherAccountId);
            command.Parameters.AddWithValue("@vault", otherVaultId);
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@device", deviceId);
            command.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = tokenHash;
            await command.ExecuteNonQueryAsync();
        }
        finally { CryptographicOperations.ZeroMemory(tokenHash); }

        var created = await new SqlServerDesktopClientStore(_fixture.ConnectionString).CreateAsync(otherAccountId,
            otherVaultId, Guid.NewGuid(), "Synthetic device", CancellationToken.None, deviceId);
        Assert.True(created is null, "A client for another account was associated with the device.");
    }

    [Fact]
    public async Task Concurrent_redemption_creates_exactly_one_device_session()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('s', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic test device");
        var code = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => service.ExchangeCodeAsync(code, request.ClientId,
            request.RedirectUri, request.State, verifier, deviceId, CancellationToken.None)));

        Assert.Single(results, result => result is not null);
        Assert.Single(results, result => result is null);
    }

    [Fact]
    public async Task Account_with_historical_verified_flag_but_no_current_proof_cannot_issue_desktop_authorization_code()
    {
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM dbo.account_email_proofs WHERE account_id=@account;";
            command.Parameters.AddWithValue("@account", _accountId);
            await command.ExecuteNonQueryAsync();
        }

        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('u', 43), DesktopAccountProtocol.CreateChallenge(new string('v', 43)),
            Guid.NewGuid(), "Synthetic unverified device");

        Assert.Null(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
    }

    [Fact]
    public async Task Previously_issued_desktop_account_bearer_is_rejected_after_current_proof_is_removed()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('p', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic proof revocation device");
        var code = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
        var token = Assert.IsType<DesktopAccountToken>(await service.ExchangeCodeAsync(code, request.ClientId,
            request.RedirectUri, request.State, verifier, deviceId, CancellationToken.None));

        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM account_email_proofs WHERE account_id=@account;";
            command.Parameters.AddWithValue("@account", _accountId);
            await command.ExecuteNonQueryAsync();
        }

        Assert.Null(await service.ResolveTokenAsync(token.Value, CancellationToken.None));
    }

    [Fact]
    public async Task Previously_issued_desktop_sync_bearer_is_rejected_after_current_proof_is_removed()
    {
        var vaultId = Guid.NewGuid();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);";
            command.Parameters.AddWithValue("@account", _accountId);
            command.Parameters.AddWithValue("@vault", vaultId);
            await command.ExecuteNonQueryAsync();
        }
        var store = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        var client = await store.CreateAsync(_accountId, vaultId, Guid.NewGuid(),
            "Synthetic proof revocation client", CancellationToken.None);
        Assert.NotNull(client);

        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM account_email_proofs WHERE account_id=@account;";
            command.Parameters.AddWithValue("@account", _accountId);
            await command.ExecuteNonQueryAsync();
        }

        Assert.Null(await store.ResolveAsync(client.Value.Token, CancellationToken.None));
    }

    [Fact]
    public async Task Code_exchange_racing_revocation_never_leaves_a_usable_device_token()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('r', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic race device");
        var code = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));

        var exchangeTask = service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, request.State, verifier, deviceId, CancellationToken.None);
        var revokeTask = service.RevokeDeviceAsync(_accountId, deviceId, CancellationToken.None);
        await Task.WhenAll(exchangeTask, revokeTask);
        var revoked = await revokeTask;
        var exchangedResult = await exchangeTask;

        Assert.True(revoked);
        if (exchangedResult is DesktopAccountToken exchanged)
            Assert.True(await service.ResolveTokenAsync(exchanged.Value, CancellationToken.None) is null,
                "A code exchange racing revocation left a usable device token.");
        Assert.True(await service.ExchangeCodeAsync(code, request.ClientId, request.RedirectUri, request.State,
            verifier, deviceId, CancellationToken.None) is null, "The authorization code remained reusable after revocation.");
    }

    [Fact]
    public async Task Concurrent_authorization_issue_and_revocation_leave_only_post_revocation_codes_pending()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('i', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic issuance race");
        var initialCode = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
        var initial = Assert.IsType<DesktopAccountToken>(await service.ExchangeCodeAsync(initialCode, request.ClientId,
            request.RedirectUri, request.State, verifier, deviceId, CancellationToken.None));
        var issueTask = service.IssueCodeAsync(_accountId, _webSessionToken, request with { State = new string('j', 43) }, CancellationToken.None);
        var revokeTask = service.RevokeDeviceAsync(_accountId, deviceId, CancellationToken.None);
        await Task.WhenAll(issueTask, revokeTask);
        var issuedAfterRace = await issueTask;
        Assert.True(await revokeTask);

        Assert.True(await service.ResolveTokenAsync(initial.Value, CancellationToken.None) is null);
        if (issuedAfterRace is null) return;

        var racedRequest = request with { State = new string('j', 43) };
        var consumedBeforeRedemption = await IsAuthorizationCodeConsumedAsync(issuedAfterRace);
        var redeemed = await service.ExchangeCodeAsync(issuedAfterRace, racedRequest.ClientId, racedRequest.RedirectUri,
            racedRequest.State, verifier, deviceId, CancellationToken.None);
        if (consumedBeforeRedemption)
            Assert.Null(redeemed);
        else
            Assert.NotNull(redeemed);
    }

    [Fact]
    public async Task Two_concurrent_device_revocations_are_idempotent()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var deviceId = Guid.NewGuid();
        var verifier = new string('v', 43);
        var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
            "http://127.0.0.1:49152/oauth/callback", new string('d', 43), DesktopAccountProtocol.CreateChallenge(verifier),
            deviceId, "Synthetic concurrent revoke");
        var code = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
        var token = Assert.IsType<DesktopAccountToken>(await service.ExchangeCodeAsync(code, request.ClientId,
            request.RedirectUri, request.State, verifier, deviceId, CancellationToken.None));

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => service.RevokeDeviceAsync(_accountId, deviceId, CancellationToken.None)));

        Assert.All(results, Assert.True);
        Assert.True(await service.ResolveTokenAsync(token.Value, CancellationToken.None) is null);
    }

    [Fact]
    public async Task Revoking_one_device_concurrently_with_another_device_grant_preserves_the_other_grant()
    {
        var service = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(_fixture.ConnectionString));
        var verifier = new string('v', 43);
        async Task<DesktopAccountToken> LinkAsync(Guid deviceId, char state)
        {
            var request = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
                "http://127.0.0.1:49152/oauth/callback", new string(state, 43), DesktopAccountProtocol.CreateChallenge(verifier),
                deviceId, "Synthetic concurrent grant device");
            var code = Assert.IsType<string>(await service.IssueCodeAsync(_accountId, _webSessionToken, request, CancellationToken.None));
            return Assert.IsType<DesktopAccountToken>(await service.ExchangeCodeAsync(code, request.ClientId,
                request.RedirectUri, request.State, verifier, deviceId, CancellationToken.None));
        }

        var revokeDeviceId = Guid.NewGuid();
        var grantDeviceId = Guid.NewGuid();
        var first = await LinkAsync(revokeDeviceId, 'a');
        var second = await LinkAsync(grantDeviceId, 'b');
        var vaultId = Guid.NewGuid();
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO vaults(vault_id) VALUES(@vault); INSERT INTO vault_memberships(account_id,vault_id,role) VALUES(@account,@vault,1);";
            command.Parameters.AddWithValue("@vault", vaultId);
            command.Parameters.AddWithValue("@account", _accountId);
            await command.ExecuteNonQueryAsync();
        }

        var clients = new SqlServerDesktopClientStore(_fixture.ConnectionString);
        var revokeTask = service.RevokeDeviceAsync(_accountId, revokeDeviceId, CancellationToken.None);
        var createTask = clients.CreateAsync(_accountId, vaultId, Guid.NewGuid(), "Synthetic second-device grant", CancellationToken.None, grantDeviceId);
        await Task.WhenAll(revokeTask, createTask);
        var revoked = await revokeTask;
        var created = await createTask;

        Assert.True(revoked);
        Assert.NotNull(created);
        Assert.True(await service.ResolveTokenAsync(first.Value, CancellationToken.None) is null);
        Assert.Equal(grantDeviceId, (await service.ResolveTokenAsync(second.Value, CancellationToken.None))?.DeviceId);
    }

    private async Task<bool> IsAuthorizationCodeConsumedAsync(string code)
    {
        var raw = Convert.FromBase64String(code.Replace('-', '+').Replace('_', '/') + "=");
        var hash = SHA256.HashData(raw);
        CryptographicOperations.ZeroMemory(raw);
        try
        {
            await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT IIF(consumed_utc IS NULL,0,1) FROM desktop_account_authorization_codes WHERE code_hash=@hash;";
            command.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = hash;
            return Convert.ToInt32(await command.ExecuteScalarAsync()) == 1;
        }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    private sealed class GatedDesktopAccountAuthStore(
        IDesktopAccountAuthStore inner,
        TaskCompletionSource<bool> entered,
        TaskCompletionSource<bool> resume) : IDesktopAccountAuthStore
    {
        public async Task<bool> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request,
            byte[] codeHash, TimeSpan lifetime, CancellationToken cancellationToken)
        {
            entered.TrySetResult(true);
            await resume.Task.WaitAsync(cancellationToken);
            return await inner.IssueCodeAsync(accountId, webSessionToken, request, codeHash, lifetime, cancellationToken);
        }

        public Task<DesktopAccountDeviceSession?> ExchangeCodeAsync(byte[] codeHash, string clientId,
            string redirectUri, string state, string challenge, Guid deviceId, byte[] tokenHash,
            TimeSpan lifetime, CancellationToken cancellationToken, string scope) =>
            inner.ExchangeCodeAsync(codeHash, clientId, redirectUri, state, challenge, deviceId, tokenHash, lifetime, cancellationToken, scope);

        public Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string token, CancellationToken cancellationToken) =>
            inner.ResolveTokenAsync(token, cancellationToken);

        public Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken) =>
            inner.RevokeDeviceAsync(accountId, deviceId, cancellationToken);
    }
}
