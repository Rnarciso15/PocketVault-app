// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PocketVault.Application.Accounts;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.IntegrationTests;

public sealed class VaultSyncCredentialStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CredentialIsStoredOnlyInsideThePrivateEnvelopeAndCanBeCleared()
    {
        var password = "synthetic master password"u8.ToArray();
        byte[]? returnedToken = null;
        try
        {
            var path = Path.Combine(_directory, "credential.db");
            Directory.CreateDirectory(_directory);
            var repository = new SqliteVaultRepository(path);
            var derivation = new Argon2idKeyDerivationService();
            var service = new VaultService(repository, derivation, new AesGcmCryptoService());
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(password);
            var security = new VaultSecurityService(repository, derivation, new AesGcmCryptoService(), new MfaKeyDerivationService(), new RecoveryKeyService());
            var masterKey = derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize);
            try { await security.CreateAsync(header, masterKey, access.VaultKey.ToArray()); }
            finally { CryptographicOperations.ZeroMemory(masterKey); }

            var store = new VaultSyncCredentialStore(security);
            var clientId = Guid.NewGuid();
            await store.SaveAsync(header, access.VaultKey.ToArray(), "synthetic-bearer-token", clientId,
                DateTimeOffset.UtcNow.AddDays(30));

            var raw = ReadSecurityMetadata(path);
            Assert.DoesNotContain("synthetic-bearer-token", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);

            var credential = await store.ReadAsync(header, access.VaultKey.ToArray());
            Assert.NotNull(credential);
            returnedToken = credential!.Token;
            Assert.Equal("synthetic-bearer-token", Encoding.UTF8.GetString(returnedToken));
            Assert.Equal(clientId, credential.ClientId);

            await store.ClearAsync(header, access.VaultKey.ToArray());
            var cleared = await store.ReadAsync(header, access.VaultKey.ToArray());
            Assert.Null(cleared);
        }
        finally
        {
            if (returnedToken is not null) CryptographicOperations.ZeroMemory(returnedToken);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task InvalidCredentialIsRejectedBeforeItReachesTheEnvelope()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var path = Path.Combine(_directory, "invalid.db");
            Directory.CreateDirectory(_directory);
            var repository = new SqliteVaultRepository(path);
            var derivation = new Argon2idKeyDerivationService();
            var service = new VaultService(repository, derivation, new AesGcmCryptoService());
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(password);
            var security = new VaultSecurityService(repository, derivation, new AesGcmCryptoService(), new MfaKeyDerivationService(), new RecoveryKeyService());
            var masterKey = derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize);
            try { await security.CreateAsync(header, masterKey, access.VaultKey.ToArray()); }
            finally { CryptographicOperations.ZeroMemory(masterKey); }

            var store = new VaultSyncCredentialStore(security);
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(header, access.VaultKey.ToArray(), "", Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(1)));
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(header, access.VaultKey.ToArray(), "synthetic\ncredential", Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(1)));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task SessionProviderLeasesTheCredentialOnlyWhileTheVaultIsUnlocked()
    {
        var password = "synthetic master password"u8.ToArray();
        SyncCredentialLease? lease = null;
        try
        {
            var path = Path.Combine(_directory, "session-credential.db");
            Directory.CreateDirectory(_directory);
            var repository = new SqliteVaultRepository(path);
            var derivation = new Argon2idKeyDerivationService();
            var service = new VaultService(repository, derivation, new AesGcmCryptoService());
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            var security = new VaultSecurityService(repository, derivation, new AesGcmCryptoService(), new MfaKeyDerivationService(), new RecoveryKeyService());
            using (var access = await service.OpenAsync(password))
            {
                var masterKey = derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize);
                try { await security.CreateAsync(header, masterKey, access.VaultKey.ToArray()); }
                finally { CryptographicOperations.ZeroMemory(masterKey); }
                await new VaultSyncCredentialStore(security).SaveAsync(header, access.VaultKey.ToArray(),
                    "synthetic-bearer-token", Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(1));
            }

            await using var sessions = new VaultSessionManager(service);
            var session = await sessions.UnlockAsync(password);
            var provider = new SessionSyncCredentialProvider(new VaultSyncCredentialStore(security), session);

            lease = await provider.AcquireAsync();
            Assert.NotNull(lease);
            Assert.Equal("synthetic-bearer-token", Encoding.ASCII.GetString(lease!.Token.Span));

            var token = lease.Token;
            lease.Dispose();
            lease = null;
            Assert.All(token.ToArray(), value => Assert.Equal((byte)0, value));
            await sessions.LockAsync();
            await Assert.ThrowsAsync<VaultLockedException>(() => provider.AcquireAsync().AsTask());
        }
        finally
        {
            lease?.Dispose();
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task RegistrationStoresTheIssuedBearerOnlyInsideThePrivateEnvelope()
    {
        var password = "synthetic master password"u8.ToArray();
        byte[]? returnedToken = null;
        try
        {
            var (repository, service, security, header, sessions) = await PrepareAsync("registration.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var issued = "synthetic-bearer-token"u8.ToArray();
            var gateway = new RegistrationGateway(issued);
            var store = new VaultSyncCredentialStore(security);
            var link = new DesktopAccountCredential(Guid.NewGuid(), "synthetic-account-device-token", DateTimeOffset.UtcNow.AddDays(10));

            await new DesktopSyncRegistrationService(store, _ => Task.FromResult<DesktopAccountCredential?>(link))
                .RegisterAsync(session, gateway, "Pen sintética", "123456");

            Assert.NotNull(gateway.Request);
            Assert.Equal(header.VaultId, gateway.Request!.VaultId);
            Assert.NotEqual(link.DeviceId, gateway.Request.ClientId);
            // A conta vem do token de dispositivo que segue no pedido; o servidor deriva o dispositivo dele.
            Assert.Equal(link.AccessToken, gateway.Request.AccountAccessToken);
            Assert.All(issued, value => Assert.Equal((byte)0, value));
            using var verificationAccess = await service.OpenAsync(password);
            var credential = await store.ReadAsync(header, verificationAccess.VaultKey.ToArray());
            Assert.NotNull(credential);
            returnedToken = credential!.Token;
            Assert.Equal("synthetic-bearer-token", Encoding.ASCII.GetString(returnedToken));
            Assert.Equal(gateway.Request.ClientId, credential.ClientId);
            Assert.DoesNotContain(link.AccessToken, gateway.Request.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("123456", gateway.Request.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            if (returnedToken is not null) CryptographicOperations.ZeroMemory(returnedToken);
            CryptographicOperations.ZeroMemory(password);
        }
    }

    [Fact]
    public async Task RegistrationWithoutAnAccountLinkNeverReachesTheNetworkAndStoresNothing()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, service, security, header, sessions) = await PrepareAsync("no-link.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var gateway = new RegistrationGateway("synthetic-bearer-token"u8.ToArray());
            var store = new VaultSyncCredentialStore(security);

            await Assert.ThrowsAsync<SyncAccountLinkRequiredException>(() =>
                new DesktopSyncRegistrationService(store, _ => Task.FromResult<DesktopAccountCredential?>(null))
                    .RegisterAsync(session, gateway, "Pen sintética", "123456"));

            Assert.Null(gateway.Request);
            using var access = await service.OpenAsync(password);
            Assert.Null(await store.ReadAsync(header, access.VaultKey.ToArray()));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ARejectedAccountLinkIsReconfirmedAndReportedAndStoresNothing()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, service, security, header, sessions) = await PrepareAsync("rejected-link.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var gateway = new RegistrationGateway("synthetic-bearer-token"u8.ToArray(), reject: new SyncAccountLinkRejectedException());
            var store = new VaultSyncCredentialStore(security);
            var link = new DesktopAccountCredential(Guid.NewGuid(), "synthetic-account-device-token", DateTimeOffset.UtcNow.AddDays(10));
            var rechecks = 0;

            await Assert.ThrowsAsync<SyncAccountLinkRejectedException>(() =>
                new DesktopSyncRegistrationService(store, _ => Task.FromResult<DesktopAccountCredential?>(link),
                    _ => { rechecks++; return Task.CompletedTask; }).RegisterAsync(session, gateway, "Pen sintética", "123456"));

            Assert.Equal(1, rechecks);
            using var access = await service.OpenAsync(password);
            Assert.Null(await store.ReadAsync(header, access.VaultKey.ToArray()));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AFailingReconfirmationNeverMasksTheOriginalRejection()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, _, security, _, sessions) = await PrepareAsync("rejected-link-failing-recheck.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var gateway = new RegistrationGateway("synthetic-bearer-token"u8.ToArray(), reject: new SyncAccountLinkRejectedException());
            var link = new DesktopAccountCredential(Guid.NewGuid(), "synthetic-account-device-token", DateTimeOffset.UtcNow.AddDays(10));

            await Assert.ThrowsAsync<SyncAccountLinkRejectedException>(() =>
                new DesktopSyncRegistrationService(new VaultSyncCredentialStore(security), _ => Task.FromResult<DesktopAccountCredential?>(link),
                    _ => throw new IOException("synthetic")).RegisterAsync(session, gateway, "Pen sintética", "123456"));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    // ---- M4 (revisão .NET de 2026-11-18): cliente órfão e TOTP gasto ----

    [Fact]
    public async Task ANetworkFailureAfterTheRequestLeftIsReportedAsUnknownAndTriesToRemoveTheOrphanClient()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, service, security, header, sessions) = await PrepareAsync("orphan-network.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var gateway = new CleanupGateway { Failure = new HttpRequestException("synthetic-network-detail") };
            var link = new DesktopAccountCredential(Guid.NewGuid(), "synthetic-account-device-token", DateTimeOffset.UtcNow.AddDays(10));

            var error = await Assert.ThrowsAsync<SyncRegistrationOutcomeUnknownException>(() =>
                new DesktopSyncRegistrationService(new VaultSyncCredentialStore(security), _ => Task.FromResult<DesktopAccountCredential?>(link))
                    .RegisterAsync(session, gateway, "Pen sintética", "123456"));

            Assert.DoesNotContain("synthetic-network-detail", error.ToString(), StringComparison.Ordinal);
            var cleaned = Assert.Single(gateway.Cleaned);
            Assert.Equal(gateway.Request!.ClientId, cleaned.ClientId);
            Assert.Equal(link.AccessToken, cleaned.Token);
            using var access = await service.OpenAsync(password);
            Assert.Null(await new VaultSyncCredentialStore(security).ReadAsync(header, access.VaultKey.ToArray()));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AFailureToSaveAfterTheServerCreatedTheClientIsReportedAndRemovesTheOrphanClient()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, service, security, header, sessions) = await PrepareAsync("orphan-save.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var gateway = new CleanupGateway { AfterIssue = () => sessions.LockAsync() };
            var link = new DesktopAccountCredential(Guid.NewGuid(), "synthetic-account-device-token", DateTimeOffset.UtcNow.AddDays(10));

            await Assert.ThrowsAsync<SyncRegistrationNotSavedException>(() =>
                new DesktopSyncRegistrationService(new VaultSyncCredentialStore(security), _ => Task.FromResult<DesktopAccountCredential?>(link))
                    .RegisterAsync(session, gateway, "Pen sintética", "123456"));

            Assert.Equal(gateway.Request!.ClientId, Assert.Single(gateway.Cleaned).ClientId);
            using var access = await service.OpenAsync(password);
            Assert.Null(await new VaultSyncCredentialStore(security).ReadAsync(header, access.VaultKey.ToArray()));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ADefinitiveRefusalNeverTriggersCleanupBecauseNoClientWasCreated()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, _, security, _, sessions) = await PrepareAsync("orphan-refusal.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var gateway = new CleanupGateway { Failure = new DefinitiveRefusal() };
            var link = new DesktopAccountCredential(Guid.NewGuid(), "synthetic-account-device-token", DateTimeOffset.UtcNow.AddDays(10));

            await Assert.ThrowsAsync<DefinitiveRefusal>(() =>
                new DesktopSyncRegistrationService(new VaultSyncCredentialStore(security), _ => Task.FromResult<DesktopAccountCredential?>(link))
                    .RegisterAsync(session, gateway, "Pen sintética", "123456"));

            Assert.Empty(gateway.Cleaned);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AFailingCleanupNeverMasksTheMainErrorAndCancellationByTheCallerStillCleansUp()
    {
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (_, _, security, _, sessions) = await PrepareAsync("orphan-cleanup-fails.db", password);
            await using var sessionOwner = sessions;
            var session = await sessions.UnlockAsync(password);
            var link = new DesktopAccountCredential(Guid.NewGuid(), "synthetic-account-device-token", DateTimeOffset.UtcNow.AddDays(10));
            var failing = new CleanupGateway { Failure = new TimeoutException(), CleanupFailure = new IOException("synthetic-cleanup-detail") };

            await Assert.ThrowsAsync<SyncRegistrationOutcomeUnknownException>(() =>
                new DesktopSyncRegistrationService(new VaultSyncCredentialStore(security), _ => Task.FromResult<DesktopAccountCredential?>(link))
                    .RegisterAsync(session, failing, "Pen sintética", "123456"));
            Assert.Equal(1, failing.CleanupAttempts);

            var cancelled = new CleanupGateway { Failure = new OperationCanceledException() };
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                new DesktopSyncRegistrationService(new VaultSyncCredentialStore(security), _ => Task.FromResult<DesktopAccountCredential?>(link))
                    .RegisterAsync(session, cancelled, "Pen sintética", "123456"));
            Assert.Single(cancelled.Cleaned);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private sealed class DefinitiveRefusal : Exception, ISyncRegistrationRefusal;

    private sealed class CleanupGateway : IDesktopSyncRegistrationGateway, IDesktopSyncClientCleanupGateway
    {
        public Exception? Failure { get; init; }
        public Exception? CleanupFailure { get; init; }
        public Func<Task>? AfterIssue { get; init; }
        public DesktopSyncRegistrationRequest? Request { get; private set; }
        public int CleanupAttempts { get; private set; }
        public List<(Guid ClientId, string Token)> Cleaned { get; } = [];

        public async Task<DesktopSyncRegistration> RegisterAsync(DesktopSyncRegistrationRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            if (Failure is not null) throw Failure;
            if (AfterIssue is not null) await AfterIssue();
            return new DesktopSyncRegistration(request.ClientId, "synthetic-bearer-token"u8.ToArray(), DateTimeOffset.UtcNow.AddDays(90));
        }

        public Task RevokeClientAsync(Guid clientId, string accountAccessToken, CancellationToken cancellationToken = default)
        {
            CleanupAttempts++;
            if (CleanupFailure is not null) throw CleanupFailure;
            Cleaned.Add((clientId, accountAccessToken));
            return Task.CompletedTask;
        }
    }

    private async Task<(SqliteVaultRepository Repository, VaultService Service, VaultSecurityService Security, VaultHeader Header,
        VaultSessionManager Sessions)> PrepareAsync(string fileName, byte[] password)
    {
        var path = Path.Combine(_directory, fileName);
        Directory.CreateDirectory(_directory);
        var repository = new SqliteVaultRepository(path);
        var derivation = new Argon2idKeyDerivationService();
        var service = new VaultService(repository, derivation, new AesGcmCryptoService());
        await service.CreateAsync(password);
        var header = await repository.ReadHeaderAsync();
        var security = new VaultSecurityService(repository, derivation, new AesGcmCryptoService(),
            new MfaKeyDerivationService(), new RecoveryKeyService());
        using (var access = await service.OpenAsync(password))
        {
            var masterKey = derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize);
            try { await security.CreateAsync(header, masterKey, access.VaultKey.ToArray()); }
            finally { CryptographicOperations.ZeroMemory(masterKey); }
        }
        return (repository, service, security, header, new VaultSessionManager(service));
    }

    private static byte[] ReadSecurityMetadata(string path)
    {
        using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT metadata FROM vault_security WHERE singleton = 1;";
        return (byte[])command.ExecuteScalar()!;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }

    private sealed class RegistrationGateway(byte[] issued, Exception? reject = null) : IDesktopSyncRegistrationGateway
    {
        public DesktopSyncRegistrationRequest? Request { get; private set; }

        public Task<DesktopSyncRegistration> RegisterAsync(DesktopSyncRegistrationRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            if (reject is not null) throw reject;
            return Task.FromResult(new DesktopSyncRegistration(request.ClientId, issued,
                DateTimeOffset.UtcNow.AddDays(90)));
        }
    }
}
