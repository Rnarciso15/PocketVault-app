// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Core.Accounts;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerRuntimeAuthEmailTests : IAsyncLifetime
{
    private readonly SqlServerDisposableFixture _fixture = new();
    private readonly SqlServerDisposableFixture _emptyFixture = new();
    private readonly PasswordHasher<AccountIdentity> _hasher = new();
    private SqlServerRuntimePrincipal _runtime = null!;
    private CustomerAccountPair _accounts = null!;
    private byte[] _totpSecret = [];
    private string _passwordHash = null!;
    private DateTimeOffset _now;
    private FrozenTimeProvider _clock = null!;

    private const string Password = "Synthetic original password 2026!";
    private const string EmailA = "ACCOUNT-A@EXAMPLE.INVALID";
    private const string EmailB = "ACCOUNT-B@EXAMPLE.INVALID";

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _emptyFixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_fixture);
        _runtime = await SqlServerRuntimePrincipal.CreateAsync(_fixture, _emptyFixture);
        _now = DateTimeOffset.UtcNow;
        _clock = new FrozenTimeProvider(_now);
        _totpSecret = RandomNumberGenerator.GetBytes(20);
        _passwordHash = _hasher.HashPassword(new AccountIdentity(_accounts.AccountA, EmailA, null, true), Password);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var seed = connection.CreateCommand();
        seed.CommandText = "UPDATE accounts SET password_hash=@hash,email_verified=1 WHERE account_id=@account; UPDATE totp_credentials SET secret_protected=@secret,last_step=0,failed_attempts=0,locked_until=NULL WHERE account_id=@account;";
        seed.Parameters.Add("@hash", System.Data.SqlDbType.NVarChar, 2048).Value = _passwordHash;
        seed.Parameters.Add("@secret", System.Data.SqlDbType.VarBinary, 1024).Value = _totpSecret;
        seed.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountA;
        await seed.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        await _emptyFixture.DisposeAsync();
        await _fixture.DisposeAsync();
        CryptographicOperations.ZeroMemory(_totpSecret);
    }

    [Fact]
    public async Task Restricted_runtime_identity_can_read_its_auth_account()
    {
        var migration = await Record.ExceptionAsync(() => new SqlServerAuthSchemaMigrator(
            new SqlServerConnectionProvider(_runtime.ForDatabase(_emptyFixture))).MigrateAsync());
        Assert.IsType<SqlException>(migration);
        await using (var empty = await SqlServerTestConnection.OpenAsync(_emptyFixture))
        await using (var tables = empty.CreateCommand())
        {
            tables.CommandText = "SELECT COUNT(*) FROM sys.tables;";
            Assert.Equal(0, Convert.ToInt32(await tables.ExecuteScalarAsync()));
        }

        await _runtime.GrantCombinedRuntimePermissionsAsync();
        var store = new SqlServerAuthStore(_runtime.ForDatabase(_fixture));

        var account = await store.FindByEmailAsync("ACCOUNT-A@EXAMPLE.INVALID", CancellationToken.None);

        Assert.Equal(_accounts.AccountA, account?.AccountId);

        var readiness = new SqlServerAuthSchemaReadinessChecker(new SqlServerConnectionProvider(_runtime.ForDatabase(_fixture)));
        await using (var lease = await readiness.AcquireServingLeaseAsync(requireLeastPrivilege: true))
            Assert.True(lease.IsHealthy);

        await using var runtime = new SqlConnection(_runtime.ForDatabase(_fixture));
        await runtime.OpenAsync();
        await using var identity = runtime.CreateCommand();
        identity.CommandText = "SELECT SUSER_SNAME(),USER_NAME(),IS_ROLEMEMBER(@role),IS_ROLEMEMBER(N'db_owner'),IS_ROLEMEMBER(N'db_ddladmin'),IS_ROLEMEMBER(N'db_datareader'),IS_ROLEMEMBER(N'db_datawriter'),IS_SRVROLEMEMBER(N'sysadmin'),HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER'),HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL'),HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE');";
        identity.Parameters.Add("@role", System.Data.SqlDbType.NVarChar, 128).Value = _runtime.RoleName;
        await using (var reader = await identity.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(_runtime.LoginName, reader.GetString(0));
            Assert.Equal(_runtime.UserName, reader.GetString(1));
            Assert.Equal(1, reader.GetInt32(2));
            for (var ordinal = 3; ordinal < 11; ordinal++) Assert.Equal(0, reader.GetInt32(ordinal));
        }

        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "UPDATE dbo.admin_principals SET permissions=permissions WHERE 1=0;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "ALTER TABLE dbo.accounts ADD runtime_probe int NULL;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "UPDATE dbo.accounts SET account_id=account_id WHERE 1=0;"); // status é atualizável só para o tombstone (ADR-0080)
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), "DELETE FROM dbo.accounts WHERE 1=0;");
        await AssertRuntimeDeniedAsync(_runtime.ForDatabase(_fixture), $"GRANT SELECT ON OBJECT::dbo.admin_principals TO [{_runtime.RoleName}];");
    }

    [Fact]
    public async Task Restricted_runtime_identity_reads_outbox_payload_after_data_protection_provider_restart()
    {
        await _runtime.GrantCombinedRuntimePermissionsAsync();
        var connectionString = _runtime.ForDatabase(_fixture);
        var keyRoot = Directory.CreateTempSubdirectory("pocketvault-outbox-keyring-");
        var keyPath = Path.Combine(keyRoot.FullName, "keys");
        Directory.CreateDirectory(keyPath);
        var message = new TransactionalEmail("synthetic@example.invalid", "Synthetic restart", "Restart payload", "<p>Restart payload</p>");
        try
        {
            using (var firstProvider = DataProtectionRestartTests.CreateProvider(keyPath))
            {
                var outbox = new SqlServerEmailOutbox(connectionString, firstProvider.GetRequiredService<IDataProtectionProvider>());
                await outbox.EnqueueAsync(message, CancellationToken.None);
            }

            using var restartedProvider = DataProtectionRestartTests.CreateProvider(keyPath);
            var restartedOutbox = new SqlServerEmailOutbox(connectionString,
                restartedProvider.GetRequiredService<IDataProtectionProvider>());
            var delivery = Assert.IsType<OutboxDelivery>(await restartedOutbox.ClaimAsync(DateTimeOffset.UtcNow, CancellationToken.None));
            try
            {
                Assert.Equal(message, restartedOutbox.Read(delivery));
                await restartedOutbox.FinishAsync(delivery, EmailDeliveryOutcome.Sent, DateTimeOffset.UtcNow, CancellationToken.None);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(delivery.Payload);
            }
        }
        finally { keyRoot.Delete(recursive: true); }
    }

    [Fact]
    public async Task Restricted_runtime_identity_completes_initial_registration_and_totp_on_empty_schema()
    {
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_emptyFixture.ConnectionString)).MigrateAsync();
        await _runtime.GrantCombinedRuntimePermissionsAsync(_emptyFixture);

        const string email = "INITIAL-REGISTRATION@EXAMPLE.INVALID";
        var registrationVault = Guid.NewGuid();
        var passwordHash = _hasher.HashPassword(new AccountIdentity(Guid.NewGuid(), email, null, false),
            "Synthetic initial registration password 2026!");
        var connectionString = _runtime.ForDatabase(_emptyFixture);
        var auth = new SqlServerAuthStore(connectionString, new SqlServerEmailOutbox(connectionString,
            new EphemeralDataProtectionProvider()));
        var pending = Assert.IsType<PendingAccountRegistration>(await auth.CreatePendingRegistrationAsync(
            registrationVault, email, passwordHash, _now, _now.AddMinutes(30), CancellationToken.None));
        var totpStore = new SqlServerTotpStore(connectionString, registrationVault);
        var protector = new TestTotpSecretProtector();
        var secret = RandomNumberGenerator.GetBytes(20);
        byte[]? protectedSecret = null;
        byte[]? loadedSecret = null;
        try
        {
            protectedSecret = protector.Protect(secret);
            var enrollment = await totpStore.CreateRegistrationEnrollmentAsync(pending.RegistrationId,
                protectedSecret, CancellationToken.None);
            loadedSecret = await totpStore.FindRegistrationEnrollmentSecretAsync(pending.RegistrationId,
                enrollment, CancellationToken.None);
            Assert.NotNull(loadedSecret);
            Assert.Equal(secret, loadedSecret);
            var step = TotpVerification.FindMatchingStep(secret, Totp.Compute(secret, _now.ToUnixTimeSeconds()),
                _now.ToUnixTimeSeconds());
            Assert.NotNull(step);

            Assert.Equal(pending.AccountId, await auth.CompletePendingRegistrationAsync(pending.RegistrationId,
                enrollment, step!.Value, registrationVault, _now, CancellationToken.None));
            var registered = await auth.FindByEmailAsync(email, CancellationToken.None);
            Assert.Equal(pending.AccountId, registered?.AccountId);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            if (protectedSecret is not null) CryptographicOperations.ZeroMemory(protectedSecret);
            if (loadedSecret is not null) CryptographicOperations.ZeroMemory(loadedSecret);
        }
    }

    [Fact]
    public async Task Restricted_runtime_identity_runs_the_invite_limits_audit_demo_and_device_flows_with_the_exact_grants()
    {
        await _runtime.GrantCombinedRuntimePermissionsAsync();
        var connectionString = _runtime.ForDatabase(_fixture);
        var outbox = new SqlServerEmailOutbox(connectionString, new EphemeralDataProtectionProvider());
        var store = new SqlServerBetaAccessStore(connectionString, outbox);
        var auth = new SqlServerAuthStore(connectionString, outbox);
        var admin = new AdminActionContext(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
        var inviteId = Guid.NewGuid();
        var code = SHA256.HashData(inviteId.ToByteArray());

        Assert.Equal(InviteCreateOutcome.Created, await store.CreateInviteAsync(inviteId, code, "runtime", admin, admin.Now.AddDays(14),
            new TransactionalEmail("runtime@example.invalid", "s", "t", "<p>h</p>"), null, CancellationToken.None));
        Assert.True(await store.UpdateLimitsAsync(25, 15_000_000_000, admin, CancellationToken.None));
        Assert.True(await store.SetEmergencyStopAsync(true, admin, CancellationToken.None));
        Assert.True(await store.SetEmergencyStopAsync(false, admin, CancellationToken.None));
        Assert.True((await store.GetUsageAsync(admin.Now, CancellationToken.None)).StorageBytes > 0);

        var pending = await auth.CreateInvitedPendingRegistrationAsync(code, "RUNTIME-INVITED@EXAMPLE.INVALID", _passwordHash, _now, _now.AddMinutes(10), CancellationToken.None);
        var enrollment = await new SqlServerTotpStore(connectionString, Guid.NewGuid()).CreateRegistrationEnrollmentAsync(pending!.RegistrationId, [1, 2, 3, 4], CancellationToken.None);
        var account = await auth.CompletePendingRegistrationAsync(pending.RegistrationId, enrollment, 3, Guid.NewGuid(), _now, CancellationToken.None);
        Assert.Equal(pending.AccountId, account);
        Assert.True(await store.RevokeInviteAsync(Guid.NewGuid(), admin, CancellationToken.None) is false);


        await AssertRuntimeDeniedAsync(connectionString, "UPDATE dbo.beta_access_audit SET detail=N'x'");
        await AssertRuntimeDeniedAsync(connectionString, "DELETE FROM dbo.beta_access_audit");
        await AssertRuntimeDeniedAsync(connectionString, "UPDATE dbo.account_invites SET code_hash=0x00");
        await AssertRuntimeDeniedAsync(connectionString, "DELETE FROM dbo.account_invites");
        await AssertRuntimeDeniedAsync(connectionString, "INSERT INTO dbo.beta_access_settings(singleton,max_active_accounts,max_storage_bytes,emergency_stop,updated_utc) VALUES(1,1,1,0,SYSDATETIMEOFFSET())");
    }

    [Fact]
    public async Task Restricted_runtime_identity_executes_auth_and_email_lifecycle_with_column_scoped_grants()
    {
        await _runtime.GrantCombinedRuntimePermissionsAsync();
        var connectionString = _runtime.ForDatabase(_fixture);
        var photos = new SqlServerAccountProfilePhotoStore(connectionString);
        byte[] syntheticPhoto = [0xff, 0xd8, 0x01, 0x02, 0xff, 0xd9];
        byte[] syntheticReplacement = [0xff, 0xd8, 0x03, 0x04, 0xff, 0xd9];
        Assert.True(await photos.ReplaceAsync(_accounts.AccountA, syntheticPhoto, CancellationToken.None));
        Assert.Equal(syntheticPhoto, await photos.ReadAsync(_accounts.AccountA, CancellationToken.None));
        Assert.True(await photos.ReplaceAsync(_accounts.AccountA, syntheticReplacement, CancellationToken.None));
        Assert.Equal(syntheticReplacement, await photos.ReadAsync(_accounts.AccountA, CancellationToken.None));
        await photos.RemoveAsync(_accounts.AccountA, CancellationToken.None);
        Assert.Null(await photos.ReadAsync(_accounts.AccountA, CancellationToken.None));
        await AssertRuntimeAllowedAsync(connectionString,
            "UPDATE dbo.transactional_email_outbox SET state=state,payload=payload,completed_utc=completed_utc,failure_code=failure_code WHERE 1=0;");
        await AssertRuntimeAllowedAsync(connectionString,
            ";WITH candidate AS (SELECT TOP(1) message_id FROM dbo.transactional_email_outbox WITH(UPDLOCK,READPAST,READCOMMITTEDLOCK,ROWLOCK) WHERE state='pending') UPDATE outbox SET state='processing',attempts=outbox.attempts+1,lease_id=NEWID(),lease_until_utc=SYSDATETIMEOFFSET() FROM dbo.transactional_email_outbox outbox JOIN candidate ON candidate.message_id=outbox.message_id WHERE 1=0;");
        var outbox = new SqlServerEmailOutbox(connectionString, new EphemeralDataProtectionProvider());
        var auth = new SqlServerAuthStore(connectionString, outbox);
        var account = Assert.IsType<AccountIdentity>(await auth.FindByEmailAsync(EmailA, CancellationToken.None));
        var totpStore = new SqlServerTotpStore(connectionString, _accounts.VaultA);
        var protector = new TestTotpSecretProtector();
        var totp = new TotpAccountService(totpStore, auth, protector, new EmptyQrRenderer(),
            NullLogger<TotpAccountService>.Instance, _clock);
        var passwordLogin = new AccountPasswordService(auth, _hasher, totp, _clock);

        var loginChallenge = await passwordLogin.BeginAsync(EmailA, Password, CancellationToken.None);
        var totpLogin = await passwordLogin.CompleteTotpAsync(loginChallenge.ChallengeId,
            Totp.Compute(_totpSecret, _now.ToUnixTimeSeconds()), CancellationToken.None);
        Assert.Equal(TotpSignInOutcome.Signed, totpLogin.Outcome);
        Assert.NotNull(totpLogin.Token);
        Assert.Equal(_accounts.AccountA, (await auth.ResolveSessionAsync(totpLogin.Token, CancellationToken.None))?.AccountId);

        var recoveryCodes = await new AccountRecoveryCodeService(auth).IssueAsync(_accounts.AccountA, CancellationToken.None);
        var recoveryChallenge = await passwordLogin.BeginAsync(EmailA, Password, CancellationToken.None);
        var recoveryLogin = await passwordLogin.CompleteRecoveryCodeAsync(recoveryChallenge.ChallengeId,
            recoveryCodes[0], CancellationToken.None);
        Assert.Equal(TotpSignInOutcome.Signed, recoveryLogin.Outcome);
        Assert.NotNull(recoveryLogin.Token);
        var recoveryReplay = await passwordLogin.CompleteRecoveryCodeAsync(recoveryChallenge.ChallengeId,
            recoveryCodes[0], CancellationToken.None);
        Assert.Equal(TotpSignInOutcome.Rejected, recoveryReplay.Outcome);

        var replacementSecret = RandomNumberGenerator.GetBytes(20);
        byte[]? protectedReplacement = null;
        byte[]? passkeyCredentialId = null;
        try
        {
            protectedReplacement = protector.Protect(replacementSecret);
            var enrollmentId = await totpStore.CreateEnrollmentAsync(_accounts.AccountA, protectedReplacement, CancellationToken.None);
            var replacementCode = Totp.Compute(replacementSecret, _now.ToUnixTimeSeconds());
            var acceptedStep = TotpVerification.FindMatchingStep(replacementSecret, replacementCode, _now.ToUnixTimeSeconds());
            Assert.NotNull(acceptedStep);
            var replacementSession = await totpStore.ConfirmEnrollmentAsync(enrollmentId,
                new EnrollmentAuthority.Session(_accounts.AccountA, recoveryLogin.Token!), acceptedStep!.Value, CancellationToken.None);
            Assert.NotNull(replacementSession);
            Assert.Null(await auth.ResolveSessionAsync(recoveryLogin.Token!, CancellationToken.None));

            passkeyCredentialId = RandomNumberGenerator.GetBytes(32);
            var passkey = new UserPasskeyInfo(passkeyCredentialId, [21, 22, 23], _now, 1, [], true, false, false, [], []);
            Assert.True(await auth.AddPasskeyForSessionAsync(account, passkey, replacementSession.Value.Token, CancellationToken.None));
            var passkeys = new SqlServerPasskeyChallengeStore(new SqlServerConnectionProvider(connectionString));
            var passkeyChallengeId = Guid.NewGuid();
            Assert.True(await passkeys.CreateAsync(new PasskeyChallenge(passkeyChallengeId, null,
                PasskeyCeremonyPurpose.Authentication, "synthetic-authentication-state", _now.AddMinutes(5)), CancellationToken.None));
            Assert.NotNull(await passkeys.ConsumeAsync(passkeyChallengeId, PasskeyCeremonyPurpose.Authentication,
                null, _now, CancellationToken.None));
            var passkeySession = await auth.UpdatePasskeyAndCreateSessionAsync(account, passkey,
                passkeyChallengeId, CancellationToken.None);
            Assert.NotNull(passkeySession);

            var pendingPasskeyId = Guid.NewGuid();
            Assert.True(await passkeys.CreateAsync(new PasskeyChallenge(pendingPasskeyId, null,
                PasskeyCeremonyPurpose.Authentication, "synthetic-pending-authentication-state", _now.AddMinutes(5)), CancellationToken.None));
            Assert.NotNull(await passkeys.ConsumeAsync(pendingPasskeyId, PasskeyCeremonyPurpose.Authentication,
                null, _now, CancellationToken.None));

            var clients = new SqlServerDesktopClientStore(connectionString);
            var firstClient = await clients.CreateAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(),
                "Synthetic client revoked directly", CancellationToken.None);
            Assert.NotNull(firstClient);
            Assert.True(await clients.RevokeAsync(_accounts.AccountA, firstClient.Value.Session.ClientId, CancellationToken.None));
            Assert.Null(await clients.ResolveAsync(firstClient.Value.Token, CancellationToken.None));
            var activeClient = await clients.CreateAsync(_accounts.AccountA, _accounts.VaultA, Guid.NewGuid(),
                "Synthetic client revoked by password reset", CancellationToken.None);
            Assert.NotNull(activeClient);

            const string verifier = "vvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvv";
            var deviceId = Guid.NewGuid();
            var deviceRequest = new DesktopAccountAuthorizationRequest(DesktopAccountProtocol.ClientId,
                "http://127.0.0.1:49152/oauth/callback", new string('q', 43),
                DesktopAccountProtocol.CreateChallenge(verifier), deviceId, "Synthetic runtime device",
                DesktopAccountProtocol.ProfilePhotoWriteScope);
            var desktopAuth = new DesktopAccountAuthService(new SqlServerDesktopAccountAuthStore(connectionString));
            var deviceCode = await desktopAuth.IssueCodeAsync(_accounts.AccountA, passkeySession.Value.Token,
                deviceRequest, CancellationToken.None);
            Assert.NotNull(deviceCode);
            var deviceToken = await desktopAuth.ExchangeCodeAsync(deviceCode, deviceRequest.ClientId,
                deviceRequest.RedirectUri, deviceRequest.State, verifier, deviceId, CancellationToken.None,
                deviceRequest.Scope);
            Assert.NotNull(deviceToken);
            Assert.Equal(DesktopAccountProtocol.ProfilePhotoWriteScope, deviceToken.Session.Scope);

            var pendingDeviceId = Guid.NewGuid();
            var pendingDeviceRequest = deviceRequest with { State = new string('r', 43), DeviceId = pendingDeviceId };
            var pendingDeviceCode = await desktopAuth.IssueCodeAsync(_accounts.AccountA, passkeySession.Value.Token,
                pendingDeviceRequest, CancellationToken.None);
            Assert.NotNull(pendingDeviceCode);

            var extension = new SqlServerExtensionAuthStore(connectionString);
            var extensionRequest = new ExtensionAuthorizationRequest("synthetic-runtime-client",
                "https://extension.example/callback", "synthetic-runtime-state", "synthetic-runtime-challenge", "vault.read");
            var extensionTransaction = await extension.StartTransactionAsync(extensionRequest, TimeSpan.FromMinutes(5), CancellationToken.None);
            Assert.True(await extension.AuthenticateTransactionAsync(extensionTransaction, _accounts.AccountA, CancellationToken.None));
            var consent = await extension.CompleteConsentAsync(extensionTransaction, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None);
            Assert.True(consent.Success);
            Assert.NotNull(consent.Code);
            var extensionToken = await extension.ExchangeCodeAsync(consent.Code.Code, extensionRequest.ClientId,
                extensionRequest.RedirectUri, extensionRequest.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None);
            Assert.NotNull(extensionToken);
            Assert.NotNull(await extension.ResolveTokenAsync(extensionToken.Token, CancellationToken.None));
            var grant = Assert.Single(await extension.ListGrantsAsync(_accounts.AccountA, CancellationToken.None));
            Assert.True(await extension.RevokeGrantAsync(grant.GrantId, _accounts.AccountA, CancellationToken.None));
            Assert.Null(await extension.ResolveTokenAsync(extensionToken.Token, CancellationToken.None));

            var secondRequest = extensionRequest with
            {
                ClientId = "synthetic-runtime-client-2",
                RedirectUri = "https://extension-second.example/callback",
                State = "synthetic-runtime-state-2"
            };
            var secondTransaction = await extension.StartTransactionAsync(secondRequest,
                TimeSpan.FromMinutes(5), CancellationToken.None);
            Assert.True(await extension.AuthenticateTransactionAsync(secondTransaction, _accounts.AccountA, CancellationToken.None));
            var secondConsent = await extension.CompleteConsentAsync(secondTransaction, true, "vault.read", TimeSpan.FromMinutes(2), CancellationToken.None);
            Assert.True(secondConsent.Success);
            Assert.NotNull(secondConsent.Code);
            var activeExtensionToken = await extension.ExchangeCodeAsync(secondConsent.Code.Code, secondRequest.ClientId,
                secondRequest.RedirectUri, secondRequest.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None);
            Assert.NotNull(activeExtensionToken);
            Assert.NotNull(await extension.ResolveTokenAsync(activeExtensionToken.Token, CancellationToken.None));
            var pendingTransaction = await extension.StartTransactionAsync(secondRequest with { State = "pending-runtime-state" },
                TimeSpan.FromMinutes(5), CancellationToken.None);
            Assert.True(await extension.AuthenticateTransactionAsync(pendingTransaction, _accounts.AccountA, CancellationToken.None));
            var pendingExtensionCode = await extension.IssueCodeAsync(pendingTransaction, TimeSpan.FromMinutes(2), CancellationToken.None);
            Assert.NotNull(pendingExtensionCode);
            var pendingExtensionToken = await extension.ExchangeCodeAsync(pendingExtensionCode.Code, secondRequest.ClientId,
                secondRequest.RedirectUri, secondRequest.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None);
            Assert.NotNull(pendingExtensionToken);

            var email = new AccountEmailService(auth, auth, outbox, _hasher, "https://pocketvault.pt", _clock);
            var encryptedVaultBeforeReset = await ReadEncryptedVaultStateAsync(_accounts.VaultA);
            var accountFactorsBeforeReset = await ReadAccountFactorStateAsync(_accounts.AccountA);
            var resetIdentity = Assert.IsType<AccountIdentity>(await auth.FindByEmailAsync(EmailA, CancellationToken.None));
            Assert.Equal(_accounts.AccountA, resetIdentity.AccountId);
            Assert.NotNull(resetIdentity.PasswordHash);
            Assert.True(await auth.HasCurrentEmailProofAsync(_accounts.AccountA, CancellationToken.None));
            await email.RequestPasswordResetAsync(EmailA, CancellationToken.None);
            var queuedReset = Assert.IsType<OutboxDelivery>(await outbox.ClaimAsync(_now, CancellationToken.None));
            Assert.True(queuedReset.IsPasswordResetRequest);
            var resetRequest = Assert.IsType<AccountPasswordResetWorkItem>(outbox.ReadWorkItem(queuedReset).PasswordResetRequest);
            await email.ProcessQueuedPasswordResetRequestAsync(resetRequest, CancellationToken.None);
            await using (var verifyReset = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var countReset = verifyReset.CreateCommand())
            {
                countReset.CommandText = "SELECT COUNT(*) FROM account_email_tokens WHERE account_id=@account AND purpose='reset' AND consumed_utc IS NULL;";
                countReset.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountA;
                Assert.Equal(1, Convert.ToInt32(await countReset.ExecuteScalarAsync()));
            }
            await outbox.FinishAsync(queuedReset, EmailDeliveryOutcome.Sent, _now, CancellationToken.None);
            var resetDelivery = Assert.IsType<OutboxDelivery>(await outbox.ClaimAsync(_now.AddSeconds(20), CancellationToken.None));
            var resetMessage = outbox.Read(resetDelivery);
            var resetToken = ExtractToken(resetMessage.TextBody, "reset");
            await outbox.FinishAsync(resetDelivery, EmailDeliveryOutcome.Sent, _now, CancellationToken.None);
            Assert.True(await email.ResetPasswordAsync(resetToken, "Synthetic replacement password 2026!", CancellationToken.None));
            Assert.Equal(encryptedVaultBeforeReset, await ReadEncryptedVaultStateAsync(_accounts.VaultA));
            Assert.Equal(accountFactorsBeforeReset, await ReadAccountFactorStateAsync(_accounts.AccountA));

            var staleSession = await auth.ResolveSessionAsync(passkeySession.Value.Token, CancellationToken.None);
            var staleClient = await clients.ResolveAsync(activeClient.Value.Token, CancellationToken.None);
            var staleDevice = await desktopAuth.ResolveTokenAsync(deviceToken.Value, CancellationToken.None);
            var staleActiveExtension = await extension.ResolveTokenAsync(activeExtensionToken.Token, CancellationToken.None);
            var staleExtension = await extension.ResolveTokenAsync(pendingExtensionToken.Token, CancellationToken.None);
            Assert.Null(staleSession);
            Assert.Null(staleClient);
            Assert.Null(staleDevice);
            Assert.Null(staleActiveExtension);
            Assert.Null(staleExtension);
            Assert.Null(await desktopAuth.ExchangeCodeAsync(pendingDeviceCode, deviceRequest.ClientId,
                deviceRequest.RedirectUri, pendingDeviceRequest.State, verifier, pendingDeviceId, CancellationToken.None));
            Assert.Null(await extension.ExchangeCodeAsync(pendingExtensionCode.Code, secondRequest.ClientId,
                secondRequest.RedirectUri, secondRequest.Challenge, TimeSpan.FromMinutes(10), CancellationToken.None));
            Assert.Null(await auth.UpdatePasskeyAndCreateSessionAsync(account, passkey, pendingPasskeyId, CancellationToken.None));

            var noticeDelivery = Assert.IsType<OutboxDelivery>(await outbox.ClaimAsync(_now.AddSeconds(40), CancellationToken.None));
            await outbox.FinishAsync(noticeDelivery, EmailDeliveryOutcome.Sent, _now.AddSeconds(40), CancellationToken.None);

            await using (var owner = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var removeProof = owner.CreateCommand())
            {
                removeProof.CommandText = "UPDATE accounts SET email_verified=0 WHERE account_id=@account; DELETE FROM account_email_proofs WHERE account_id=@account;";
                removeProof.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = _accounts.AccountA;
                await removeProof.ExecuteNonQueryAsync();
            }

            var unprovenIdentity = Assert.IsType<AccountIdentity>(await auth.FindByAccountIdAsync(_accounts.AccountA, CancellationToken.None));
            var unprovenResetHash = SHA256.HashData("synthetic-runtime-unproven-reset-token"u8);
            var unprovenResetMessage = new TransactionalEmail(EmailA, "Synthetic reset", "Synthetic reset", "<p>Synthetic reset</p>");
            Assert.False(await auth.CreateTokenAsync(_accounts.AccountA, "reset", null, unprovenResetHash, _now.AddMinutes(35),
                _now.AddMinutes(65), CancellationToken.None, unprovenResetMessage, expectedEmail: EmailA,
                expectedPasswordHash: unprovenIdentity.PasswordHash));

            var verificationHash = SHA256.HashData("synthetic-runtime-verification-token"u8);
            var verificationMessage = new TransactionalEmail(EmailA, "Synthetic verification", "Synthetic verify action", "<p>Synthetic verification</p>");
            Assert.True(await auth.CreateTokenAsync(_accounts.AccountA, "verify", null, verificationHash, _now,
                _now.AddMinutes(30), CancellationToken.None, verificationMessage, expectedEmail: EmailA));
            Assert.True(await auth.ApplyEmailTokenAsync(verificationHash, "verify", null, null, _now, CancellationToken.None));
            Assert.True(await auth.HasCurrentEmailProofAsync(_accounts.AccountA, CancellationToken.None));
            var verificationDelivery = Assert.IsType<OutboxDelivery>(await outbox.ClaimAsync(_now.AddSeconds(60), CancellationToken.None));
            await outbox.FinishAsync(verificationDelivery, EmailDeliveryOutcome.Sent, _now.AddSeconds(60), CancellationToken.None);

            var newEmail = "ACCOUNT-A-RENAMED@EXAMPLE.INVALID";
            var newIdentity = Assert.IsType<AccountIdentity>(await auth.FindByAccountIdAsync(_accounts.AccountA, CancellationToken.None));
            var changeHash = SHA256.HashData("synthetic-runtime-change-email-token"u8);
            var changeMessage = new TransactionalEmail(newEmail, "Synthetic email change", "Synthetic change action", "<p>Synthetic email change</p>");
            Assert.True(await auth.CreateTokenAsync(_accounts.AccountA, "change-email", newEmail, changeHash, _now.AddMinutes(1),
                _now.AddMinutes(31), CancellationToken.None, changeMessage, expectedEmail: EmailA,
                expectedPasswordHash: newIdentity.PasswordHash));
            var sessionBeforeEmailChange = await auth.CreateSessionAsync(_accounts.AccountA, CancellationToken.None);
            Assert.NotNull(sessionBeforeEmailChange);
            var encryptedVaultBeforeEmailChange = await ReadEncryptedVaultStateAsync(_accounts.VaultA);
            Assert.True(await auth.ApplyEmailTokenAsync(changeHash, "change-email", null, null, _now.AddMinutes(2), CancellationToken.None));
            Assert.Equal(newEmail, (await auth.FindByAccountIdAsync(_accounts.AccountA, CancellationToken.None))?.EmailNormalized);
            Assert.True(await auth.HasCurrentEmailProofAsync(_accounts.AccountA, CancellationToken.None));
            Assert.Equal(encryptedVaultBeforeEmailChange, await ReadEncryptedVaultStateAsync(_accounts.VaultA));
            Assert.Null(await auth.ResolveSessionAsync(sessionBeforeEmailChange.Value.Token, CancellationToken.None));
            var changeDelivery = Assert.IsType<OutboxDelivery>(await outbox.ClaimAsync(_now.AddSeconds(80), CancellationToken.None));
            await outbox.FinishAsync(changeDelivery, EmailDeliveryOutcome.Sent, _now.AddSeconds(80), CancellationToken.None);

            var validHash = SHA256.HashData("synthetic-runtime-valid-retained-token"u8);
            var validMessage = new TransactionalEmail(EmailB, "Synthetic retained action", "Synthetic retained action", "<p>Synthetic retained action</p>");
            Assert.True(await auth.CreateTokenAsync(_accounts.AccountB, "verify", null, validHash, _now,
                _now.AddMinutes(30), CancellationToken.None, validMessage, expectedEmail: EmailB));
            var retainedDelivery = Assert.IsType<OutboxDelivery>(await outbox.ClaimAsync(_now.AddSeconds(100), CancellationToken.None));
            await outbox.FinishAsync(retainedDelivery, EmailDeliveryOutcome.Sent, _now.AddSeconds(100), CancellationToken.None);

            var oldTime = _now.AddDays(-8);
            var oldId = Guid.NewGuid();
            await using (var owner = await SqlServerTestConnection.OpenAsync(_fixture))
            await using (var seedOld = owner.CreateCommand())
            {
                seedOld.CommandText = "UPDATE account_email_tokens SET created_utc=@old,expires_utc=DATEADD(hour,1,@old),consumed_utc=@old WHERE token_hash=@hash; INSERT INTO transactional_email_outbox(message_id,account_id,payload,state,attempts,created_utc,expires_utc,next_attempt_utc,completed_utc,failure_code) VALUES(@id,NULL,NULL,'sent',1,@old,DATEADD(hour,1,@old),@old,@old,'accepted');";
                seedOld.Parameters.Add("@old", System.Data.SqlDbType.DateTimeOffset).Value = oldTime;
                seedOld.Parameters.Add("@hash", System.Data.SqlDbType.VarBinary, 32).Value = verificationHash;
                seedOld.Parameters.Add("@id", System.Data.SqlDbType.UniqueIdentifier).Value = oldId;
                Assert.Equal(2, await seedOld.ExecuteNonQueryAsync());
            }

            await outbox.MaintainAsync(_now, CancellationToken.None);
            await outbox.MaintainAsync(_now, CancellationToken.None);
            await using var verifyConnection = await SqlServerTestConnection.OpenAsync(_fixture);
            await using var verify = verifyConnection.CreateCommand();
            verify.CommandText = "SELECT (SELECT COUNT(*) FROM account_email_tokens WHERE token_hash=@oldHash),(SELECT COUNT(*) FROM account_email_tokens WHERE token_hash=@validHash AND consumed_utc IS NULL AND expires_utc>@now),(SELECT COUNT(*) FROM transactional_email_outbox WHERE message_id=@id);";
            verify.Parameters.Add("@oldHash", System.Data.SqlDbType.VarBinary, 32).Value = verificationHash;
            verify.Parameters.Add("@validHash", System.Data.SqlDbType.VarBinary, 32).Value = validHash;
            verify.Parameters.Add("@now", System.Data.SqlDbType.DateTimeOffset).Value = _now;
            verify.Parameters.Add("@id", System.Data.SqlDbType.UniqueIdentifier).Value = oldId;
            await using var retained = await verify.ExecuteReaderAsync();
            Assert.True(await retained.ReadAsync());
            Assert.Equal(0, retained.GetInt32(0));
            Assert.Equal(1, retained.GetInt32(1));
            Assert.Equal(0, retained.GetInt32(2));

            CryptographicOperations.ZeroMemory(verificationHash);
            CryptographicOperations.ZeroMemory(changeHash);
            CryptographicOperations.ZeroMemory(validHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(replacementSecret);
            if (protectedReplacement is not null) CryptographicOperations.ZeroMemory(protectedReplacement);
            if (passkeyCredentialId is not null) CryptographicOperations.ZeroMemory(passkeyCredentialId);
        }
    }

    private static async Task AssertRuntimeDeniedAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
    }

    private async Task<(string Header, string Records, string Changes, string State, string Snapshots, string SnapshotRecords, string Documents)> ReadEncryptedVaultStateAsync(Guid vaultId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT format_version,schema_version,kdf_algorithm,kdf_memory_kib,kdf_iterations,kdf_parallelism,
                        salt,vault_key_id,wrapped_vault_key
                 FROM vault_headers WHERE vault_id=@vault FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                (SELECT record_type,record_id,revision,envelope,is_deleted
                 FROM encrypted_vault_records WHERE vault_id=@vault ORDER BY record_type,record_id FOR JSON PATH),
                (SELECT store_version,record_type,record_id,revision,is_deleted,envelope
                 FROM vault_changes WHERE vault_id=@vault ORDER BY store_version FOR JSON PATH),
                (SELECT store_version FROM vault_state WHERE vault_id=@vault FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                (SELECT snapshot_id,store_version,expires_utc
                 FROM vault_sync_snapshots WHERE vault_id=@vault ORDER BY snapshot_id FOR JSON PATH),
                (SELECT r.snapshot_id,r.record_type,r.record_id,r.revision,r.envelope
                 FROM vault_sync_snapshot_records r JOIN vault_sync_snapshots s ON s.snapshot_id=r.snapshot_id
                 WHERE s.vault_id=@vault ORDER BY r.snapshot_id,r.record_type,r.record_id FOR JSON PATH),
                (SELECT content_id,state,total_chunks,total_plaintext_bytes,ciphertext_bytes,header
                 FROM document_contents WHERE vault_id=@vault ORDER BY content_id FOR JSON PATH);
            """;
        command.Parameters.Add("@vault", System.Data.SqlDbType.UniqueIdentifier).Value = vaultId;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        static string Json(SqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? string.Empty : reader.GetString(ordinal);
        return (Json(reader, 0), Json(reader, 1), Json(reader, 2), Json(reader, 3), Json(reader, 4), Json(reader, 5), Json(reader, 6));
    }

    private async Task<(int Totp, int Passkeys, int RecoveryCodes)> ReadAccountFactorStateAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM totp_credentials WHERE account_id=@account),(SELECT COUNT(*) FROM passkey_credentials WHERE account_id=@account),(SELECT COUNT(*) FROM account_recovery_codes WHERE account_id=@account);";
        command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private static async Task AssertRuntimeAllowedAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static string ExtractToken(string body, string purpose)
    {
        var match = Regex.Match(body, $@"#{purpose}=([A-Za-z0-9_-]{{43}})", RegexOptions.CultureInvariant);
        Assert.True(match.Success, "The synthetic email did not contain its action token.");
        return match.Groups[1].Value;
    }

    private sealed class TestTotpSecretProtector : ITotpSecretProtector
    {
        public byte[] Protect(ReadOnlySpan<byte> value) => value.ToArray();
        public byte[]? Unprotect(byte[] protectedValue) => protectedValue.ToArray();
    }

    private sealed class EmptyQrRenderer : ITotpQrRenderer
    {
        public string[] Rows(string text) => [];
    }

    private sealed class FrozenTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
