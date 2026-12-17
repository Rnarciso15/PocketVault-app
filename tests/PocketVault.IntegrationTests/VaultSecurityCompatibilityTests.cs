// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Compatibility evidence for the additive <c>vault_security</c> table (ADR-0010).
/// </summary>
/// <remarks>
/// The table arrived without an ADR and without a versioned migration. These tests exist
/// because the regularisation rests on one claim — the change is additive and does not touch
/// what the header authenticates — and a claim of that kind has to be executable. Every
/// credential here is synthetic.
/// </remarks>
public sealed class VaultSecurityCompatibilityTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AVaultWithoutTheSecurityTableStillOpensReadsAndWrites()
    {
        var path = NewPath("legacy.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = Service(path);
            await service.CreateAsync(password);
            using (var seeding = await service.OpenAsync(password)) await service.CreateEntryAsync(seeding, Entry("Antes"));

            // Um cofre anterior à tabela, reproduzido a sério: a tabela deixa de existir.
            DropSecurityTable(path);
            Assert.False(TableExists(path, "vault_security"));

            var reopened = Service(path);
            using var access = await reopened.OpenAsync(password);
            var entries = await reopened.ReadEntriesAsync(access);
            Assert.Single(entries);
            Assert.Equal("Antes", entries[0].Name);
            var written = await reopened.CreateEntryAsync(access, Entry("Depois"));
            Assert.Equal("Depois", written.Name);
            Assert.Equal(2, (await reopened.ReadEntriesAsync(access)).Count);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task TheSchemaVersionStaysAtOneAndNoMigrationIsRecorded()
    {
        var path = NewPath("version.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var service = Service(path);
            await service.CreateAsync(password);
            DropSecurityTable(path);
            using (await Service(path).OpenAsync(password)) { }

            // Deliberado: o schema_version entra nos dados autenticados de cada envelope,
            // por isso incrementá-lo invalidaria a autenticação de todos os cofres já
            // existentes. Uma tabela aditiva não é motivo para partir os cofres de ninguém.
            Assert.Equal(1L, ScalarLong(path, "SELECT schema_version FROM vault_header WHERE singleton = 1;"));
            Assert.Equal(0L, ScalarLong(path, "SELECT COUNT(*) FROM migrations;"));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AVaultCarryingSecurityMetadataStillOpensWithThePasswordAlone()
    {
        var path = NewPath("mfa.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            var recoveryKey = await new MfaVaultService(service, repository, new Argon2idKeyDerivationService(),
                Security(repository), new RecoveryKeyService()).CreateWithRecoveryAsync(password);
            Assert.False(string.IsNullOrWhiteSpace(recoveryKey));

            // O segundo fator não está ligado ao desbloqueio, e o cofre tem de continuar a
            // abrir exatamente como abria antes de a tabela existir.
            using var access = await service.OpenAsync(password);
            var created = await service.CreateEntryAsync(access, Entry("Com metadados"));
            Assert.Equal("Com metadados", (await service.ReadEntryAsync(access, created.Id))!.Name);
            Assert.True(TableExists(path, "vault_security"));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task InitialRecoveryMetadataFailureCanBeRetriedWithoutReplacingTheHeader()
    {
        var path = NewPath("create-retry.db");
        var password = "synthetic master password"u8.ToArray();
        string? recoveryKey = null;
        try
        {
            var inner = new SqliteVaultRepository(path);
            var repository = new FailFirstSecurityMetadataRepository(inner);
            var derivation = new CompatibilityTestDerivation();
            var vault = new VaultService(repository, derivation, new AesGcmCryptoService());
            var security = new VaultSecurityService(repository, derivation, new AesGcmCryptoService(),
                new MfaKeyDerivationService(), new RecoveryKeyService());
            var creation = new MfaVaultService(vault, repository, derivation, security, new RecoveryKeyService());

            await Assert.ThrowsAsync<IOException>(() => creation.CreateWithRecoveryAsync(password));
            var persistedHeader = await inner.ReadHeaderAsync();
            Assert.Null(await inner.ReadSecurityMetadataAsync(persistedHeader.VaultId));

            var retries = await Task.WhenAll(
                CaptureRecoveryAttemptAsync(creation, password),
                CaptureRecoveryAttemptAsync(creation, password));
            var successfulRetry = Assert.Single(retries, result => result.RecoveryKey is not null);
            Assert.IsType<InvalidOperationException>(Assert.Single(retries, result => result.Failure is not null).Failure);
            recoveryKey = successfulRetry.RecoveryKey!;
            Assert.False(string.IsNullOrWhiteSpace(recoveryKey));
            var metadata = await inner.ReadSecurityMetadataAsync(persistedHeader.VaultId);
            Assert.NotNull(metadata?.RecoveryEnvelope);
            Assert.Equal(persistedHeader.VaultId, (await inner.ReadHeaderAsync()).VaultId);
            using var access = await vault.OpenAsync(password);
            Assert.False(access.IsRevoked);
        }
        finally
        {
            // The assertion path must never leave the synthetic KDF thread waiting on its gate.
            // Other tests use the same pattern below for independent KDF scenarios.
            CryptographicOperations.ZeroMemory(password);
            recoveryKey = null;
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task CancellationDuringKdfZeroesTheLateResultAndDoesNotPublishASession()
    {
        var path = NewPath("kdf-cancel.db");
        var password = "synthetic master password"u8.ToArray();
        BarrierKeyDerivation? derivation = null;
        try
        {
            var repository = new SqliteVaultRepository(path);
            derivation = new BarrierKeyDerivation();
            var vault = new VaultService(repository, derivation, new AesGcmCryptoService());
            await vault.CreateAsync(password);
            await using var sessions = new VaultSessionManager(vault);
            using var cancellation = new CancellationTokenSource();
            derivation!.BlockNextDerivation();

            var unlock = sessions.UnlockAsync(password, cancellation.Token);
            await derivation!.DerivationEntered.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            derivation?.ReleaseDerivation();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unlock);
            Assert.Null(sessions.Current);
            Assert.All(derivation!.BlockedResult!, value => Assert.Equal(0, value));

            var nextSession = await sessions.UnlockAsync(password);
            Assert.True(nextSession.IsUnlocked);
            await sessions.LockAsync();
        }
        finally
        {
            derivation?.ReleaseDerivation();
            CryptographicOperations.ZeroMemory(password);
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task RevocationDuringKdfPreventsLateSessionPublicationAndTheNextUnlockWorks()
    {
        var path = NewPath("kdf-revoke.db");
        var password = "synthetic master password"u8.ToArray();
        BarrierKeyDerivation? derivation = null;
        try
        {
            var repository = new SqliteVaultRepository(path);
            derivation = new BarrierKeyDerivation();
            var vault = new VaultService(repository, derivation, new AesGcmCryptoService());
            await vault.CreateAsync(password);
            await using var sessions = new VaultSessionManager(vault);
            derivation!.BlockNextDerivation();

            var unlock = sessions.UnlockAsync(password);
            await derivation!.DerivationEntered.WaitAsync(TimeSpan.FromSeconds(10));
            sessions.RevokeCurrent();
            derivation?.ReleaseDerivation();

            await Assert.ThrowsAsync<VaultLockedException>(() => unlock);
            Assert.Null(sessions.Current);
            Assert.All(derivation!.BlockedResult!, value => Assert.Equal(0, value));

            var nextSession = await sessions.UnlockAsync(password);
            Assert.True(nextSession.IsUnlocked);
            await sessions.LockAsync();
        }
        finally
        {
            derivation?.ReleaseDerivation();
            CryptographicOperations.ZeroMemory(password);
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task ManualLockQueuedDuringKdfLeavesTheVaultLockedAfterUnlockFinishes()
    {
        var path = NewPath("kdf-lock.db");
        var password = "synthetic master password"u8.ToArray();
        BarrierKeyDerivation? derivation = null;
        try
        {
            var repository = new SqliteVaultRepository(path);
            derivation = new BarrierKeyDerivation();
            var vault = new VaultService(repository, derivation, new AesGcmCryptoService());
            await vault.CreateAsync(password);
            await using var sessions = new VaultSessionManager(vault);
            derivation!.BlockNextDerivation();

            var unlock = sessions.UnlockAsync(password);
            await derivation!.DerivationEntered.WaitAsync(TimeSpan.FromSeconds(10));
            var lockRequest = sessions.LockAsync();
            Assert.False(lockRequest.IsCompleted);
            derivation?.ReleaseDerivation();

            var unlocked = await unlock;
            await lockRequest;

            Assert.False(unlocked.IsUnlocked);
            Assert.Null(sessions.Current);
        }
        finally
        {
            derivation?.ReleaseDerivation();
            CryptographicOperations.ZeroMemory(password);
            SqliteConnection.ClearAllPools();
        }
    }

    [Fact]
    public async Task TheRecoveryEnvelopeUnwrapsTheSameVaultKeyAsThePassword()
    {
        var path = NewPath("recovery.db");
        var password = "synthetic master password"u8.ToArray();
        byte[]? recoveryKey = null;
        try
        {
            var repository = new SqliteVaultRepository(path);
            var derivation = new Argon2idKeyDerivationService();
            var service = new VaultService(repository, derivation, new AesGcmCryptoService());
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var byPassword = await service.OpenAsync(password);
            var masterKey = derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize);

            var security = Security(repository);
            var created = await security.CreateAsync(header, masterKey, byPassword.VaultKey.ToArray());
            recoveryKey = created.RecoveryKey;

            using var byRecovery = await security.OpenWithRecoveryAsync(header, masterKey, recoveryKey);

            Assert.True(byPassword.VaultKey.SequenceEqual(byRecovery.VaultKey));
            // Exige a master key na mesma: substitui um segundo fator perdido, e não recupera
            // uma password esquecida.
            await Assert.ThrowsAsync<VaultAuthenticationException>(
                () => security.OpenWithRecoveryAsync(header, masterKey, new byte[32]));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            if (recoveryKey is not null) CryptographicOperations.ZeroMemory(recoveryKey);
        }
    }

    [Fact]
    public async Task TheTotpSecretRoundTripsAndNeverAppearsInTheClearOnDisk()
    {
        var path = NewPath("totp.db");
        var password = "synthetic master password"u8.ToArray();
        var secret = "12345678901234567890"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var derivation = new Argon2idKeyDerivationService();
            var service = new VaultService(repository, derivation, new AesGcmCryptoService());
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(password);
            var security = Security(repository);
            await security.CreateAsync(header, derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize), access.VaultKey.ToArray());

            await security.EnrolTotpAsync(header, access.VaultKey.ToArray(), secret, new TotpParameters(TotpAlgorithm.Sha256, 8, 60));

            var stored = await security.ReadTotpAsync(header, access.VaultKey.ToArray());
            Assert.NotNull(stored);
            Assert.Equal(secret, stored!.Value.Secret);
            Assert.Equal(TotpAlgorithm.Sha256, stored.Value.Parameters.Algorithm);
            Assert.Equal(8, stored.Value.Parameters.Digits);
            Assert.Equal(60, stored.Value.Parameters.PeriodSeconds);

            // O bloco de metadados é JSON em claro na pen. A forma do código pode lá estar; o
            // segredo não. É esta a diferença entre "cifrado com a chave do cofre" e "guardado
            // ao lado dela".
            var metadata = Metadata(path);
            Assert.DoesNotContain(secret, metadata);
            Assert.DoesNotContain("12345678901234567890", System.Text.Encoding.UTF8.GetString(metadata), StringComparison.Ordinal);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task RemovingTheEnrolmentClearsItAndMovesTheGenerationOn()
    {
        var path = NewPath("totp-off.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var derivation = new Argon2idKeyDerivationService();
            var service = new VaultService(repository, derivation, new AesGcmCryptoService());
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(password);
            var security = Security(repository);
            await security.CreateAsync(header, derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize), access.VaultKey.ToArray());
            var enrolled = await security.EnrolTotpAsync(header, access.VaultKey.ToArray(), "12345678901234567890"u8.ToArray(), TotpParameters.Default);
            Assert.True(await security.IsTotpEnrolledAsync(header.VaultId));

            var removed = await security.RemoveTotpAsync(header);

            Assert.False(await security.IsTotpEnrolledAsync(header.VaultId));
            Assert.Null(await security.ReadTotpAsync(header, access.VaultKey.ToArray()));
            // A geração sobe para que uma cópia antiga dos metadados não passe por corrente.
            Assert.True(removed.Generation > enrolled.Generation);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AVaultWithNoSecurityMetadataRefusesEnrolmentWithAReason()
    {
        var path = NewPath("totp-legacy.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
            await service.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using var access = await service.OpenAsync(password);

            // Um cofre criado antes dos metadados: recusa com uma razão em vez de rebentar.
            await Assert.ThrowsAsync<VaultFormatException>(() =>
                Security(repository).EnrolTotpAsync(header, access.VaultKey.ToArray(), "12345678901234567890"u8.ToArray(), TotpParameters.Default));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private static byte[] Metadata(string path)
    {
        using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT metadata FROM vault_security WHERE singleton = 1;";
        return (byte[])command.ExecuteScalar()!;
    }

    [Fact]
    public async Task TheTotpShapeIsNoLongerReadableInTheMetadataBlock()
    {
        var path = NewPath("private.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (header, access, security) = await NewVaultWithSecurityAsync(path, password);
            using (access)
            {
                // Uma forma invulgar de propósito: se aparecer em claro, aparece de forma
                // inconfundível, em vez de se esconder atrás dos valores por omissão.
                await security.EnrolTotpAsync(header, access.VaultKey.ToArray(), "12345678901234567890"u8.ToArray(),
                    new TotpParameters(TotpAlgorithm.Sha512, 8, 90));

                var clear = System.Text.Encoding.UTF8.GetString(Metadata(path));
                Assert.DoesNotContain("Sha512", clear, StringComparison.OrdinalIgnoreCase);
                // O nome da propriedade fica, com valor nulo. Isso não revela nada, e afirmá-lo
                // é mais forte do que exigir que o nome desapareça: prova que foi limpo de
                // propósito, e não que nunca lá esteve.
                Assert.Contains("\"TotpSettings\":null", clear, StringComparison.Ordinal);

                // E continua legível para quem tem a chave.
                var stored = await security.ReadTotpAsync(header, access.VaultKey.ToArray());
                Assert.NotNull(stored);
                Assert.Equal(TotpAlgorithm.Sha512, stored!.Value.Parameters.Algorithm);
                Assert.Equal(90, stored.Value.Parameters.PeriodSeconds);
            }
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task SecurityMetadataReadPreservesLargeUnknownAdditiveFields()
    {
        var path = NewPath("large-security-metadata.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (header, access, _) = await NewVaultWithSecurityAsync(path, password);
            using (access)
            {
                var repository = Repository(path);
                var existing = Assert.IsType<VaultSecurityMetadata>(await repository.ReadSecurityMetadataAsync(header.VaultId));
                var node = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(existing))!.AsObject();
                node["FutureExtension"] = new string('x', 2 * 1024 * 1024);
                var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(node);
                using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
                await connection.OpenAsync();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE vault_security SET metadata = $metadata WHERE singleton = 1;";
                command.Parameters.AddWithValue("$metadata", json);
                Assert.Equal(1, await command.ExecuteNonQueryAsync());

                var read = await repository.ReadSecurityMetadataAsync(header.VaultId);
                Assert.NotNull(read);
                Assert.Equal(header.VaultId, read!.VaultId);
                Assert.Equal(existing.Generation, read.Generation);
            }
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task PrivateMetadataRoundTripsAndTheSaltStaysReadable()
    {
        var path = NewPath("private-round.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var (header, access, security) = await NewVaultWithSecurityAsync(path, password);
            using (access)
            {
                await security.WritePrivateAsync(header, access.VaultKey.ToArray(),
                    new VaultPrivateMetadata(AutoLock: new AutoLockSettings(15, true)));

                var read = await security.ReadPrivateAsync(header, access.VaultKey.ToArray());
                Assert.Equal(15, read.AutoLock!.Minutes);
                Assert.True(read.AutoLock.LockOnMinimize);

                // O salt de recuperação tem de continuar legível: é preciso antes de existir
                // VEK, e um salt não é segredo.
                var stored = await Repository(path).ReadSecurityMetadataAsync(header.VaultId);
                Assert.NotNull(stored);
                Assert.NotEmpty(stored!.RecoverySalt);
                // Nomes, não números: um "15" pode aparecer por acaso em base64 e o teste
                // passaria ou falharia por sorte.
                var clear = System.Text.Encoding.UTF8.GetString(Metadata(path));
                Assert.DoesNotContain("AutoLock", clear, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("LockOnMinimize", clear, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task TotpTrustSurvivesPasswordLocksAndTimeButNotRevocationOrANewProcess()
    {
        var path = NewPath("totp-window.db");
        var password = "synthetic master password"u8.ToArray();
        var (header, access, security) = await NewVaultWithSecurityAsync(path, password);
        access.Dispose();
        var clock = new TotpClock();
        var totp = new SessionTotpService(Repository(path), security, clock);
        await using var sessions = new VaultSessionManager(Service(path));
        var session = await sessions.UnlockAsync(password);
        Assert.False(await totp.IsVerificationRequiredAsync(session));
        var enrolment = await totp.BeginEnrolmentAsync(session);
        Assert.True(await totp.ConfirmEnrolmentAsync(session, enrolment,
            Totp.Compute(enrolment.Secret, clock.UtcNow.ToUnixTimeSeconds())));
        Assert.False(await totp.IsVerificationRequiredAsync(session));
        await sessions.LockAsync();
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => sessions.UnlockAsync("wrong synthetic password"u8.ToArray()));
        session = await sessions.UnlockAsync(password);

        // ADR-0110: sem expiração por tempo. Passadas muitas horas, a confirmação continua válida.
        clock.Advance(TimeSpan.FromHours(30));
        Assert.False(await totp.IsVerificationRequiredAsync(session));
        await sessions.LockAsync();
        session = await sessions.UnlockAsync(password);
        Assert.False(await totp.IsVerificationRequiredAsync(session));

        // Um processo novo (novo serviço) não herda a confiança: pede o código outra vez.
        Assert.True(await new SessionTotpService(Repository(path), security, clock).IsVerificationRequiredAsync(session));

        // Revogar obriga a novo código; um código errado não restabelece a confiança, um certo sim.
        totp.RevokeVerification();
        Assert.True(await totp.IsVerificationRequiredAsync(session));
        Assert.False(await totp.VerifyAsync(session, "invalid"));
        Assert.True(await totp.IsVerificationRequiredAsync(session));
        Assert.True(await totp.VerifyAsync(session, Totp.Compute(enrolment.Secret, clock.UtcNow.ToUnixTimeSeconds())));
        Assert.False(await totp.IsVerificationRequiredAsync(session));

        await totp.DisableAsync(session);
        Assert.False(await totp.IsVerificationRequiredAsync(session));
        CryptographicOperations.ZeroMemory(enrolment.Secret);
        CryptographicOperations.ZeroMemory(password);
    }

    [Fact]
    public async Task TotpEnrolmentDoesNotPersistWhenSessionIsRevokedBeforeSqliteCommitBarrier()
    {
        var path = NewPath("totp-revoked-write.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            var repository = new SqliteVaultRepository(path);
            var derivation = new Argon2idKeyDerivationService();
            var vault = new VaultService(repository, derivation, new AesGcmCryptoService());
            await vault.CreateAsync(password);
            var header = await repository.ReadHeaderAsync();
            using (var access = await vault.OpenAsync(password))
            {
                var masterKey = derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize);
                try { await Security(repository).CreateAsync(header, masterKey, access.VaultKey.ToArray()); }
                finally { CryptographicOperations.ZeroMemory(masterKey); }
            }

            var blockedRepository = new BlockingSecurityMetadataCommitRepository(repository);
            var security = Security(blockedRepository);
            var totp = new SessionTotpService(blockedRepository, security, new TotpClock());
            await using var sessions = new VaultSessionManager(new VaultService(blockedRepository, derivation, new AesGcmCryptoService()));
            var session = await sessions.UnlockAsync(password);
            var enrolment = await totp.BeginEnrolmentAsync(session);
            try
            {
                var confirmation = totp.ConfirmEnrolmentAsync(session, enrolment,
                    Totp.Compute(enrolment.Secret, new TotpClock().UtcNow.ToUnixTimeSeconds()));
                await blockedRepository.CommitEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

                // The database commit has entered its non-cancellable section. Revocation is
                // synchronous and must prevent this stale session from committing metadata.
                sessions.RevokeCurrent();
                blockedRepository.AllowCommit.TrySetResult();

                await Assert.ThrowsAsync<VaultLockedException>(() => confirmation.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Null((await repository.ReadSecurityMetadataAsync(header.VaultId))?.TotpEnvelope);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(enrolment.Secret);
                blockedRepository.AllowCommit.TrySetResult();
            }
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private sealed class BlockingSecurityMetadataCommitRepository(IVaultRepository inner) : IVaultRepository
    {
        public TaskCompletionSource CommitEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowCommit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, CancellationToken cancellationToken = default) =>
            CommitAfterBlockAsync(metadata, cancellationToken);

        public async Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, VaultAccess access,
            CancellationToken cancellationToken = default)
        {
            CommitEntered.TrySetResult();
            await AllowCommit.Task.ConfigureAwait(false);
            // The wrapper stands in for the SQLite provider after it has entered its
            // non-cancellable write section. The production provider must still check the
            // access barrier immediately before committing.
            await inner.ReplaceSecurityMetadataAsync(metadata, access, CancellationToken.None).ConfigureAwait(false);
        }

        private async Task CommitAfterBlockAsync(VaultSecurityMetadata metadata, CancellationToken cancellationToken)
        {
            CommitEntered.TrySetResult();
            await AllowCommit.Task.ConfigureAwait(false);
            // This branch models a SQLite commit that already entered its synchronous provider
            // call before cancellation; cancellation cannot unwind that commit.
            await inner.ReplaceSecurityMetadataAsync(metadata, CancellationToken.None).ConfigureAwait(false);
        }

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => inner.CreateAsync(header, cancellationToken);
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => inner.ReadHeaderAsync(cancellationToken);
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => inner.UpdateHeaderAsync(header, cancellationToken);
        public Task<VaultSecurityMetadata?> ReadSecurityMetadataAsync(Guid vaultId, CancellationToken cancellationToken = default) => inner.ReadSecurityMetadataAsync(vaultId, cancellationToken);
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => inner.ReadEntriesAsync(cancellationToken);
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => inner.ReadEntryAsync(entryId, cancellationToken);
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => inner.CreateEntryAsync(entry, cancellationToken);
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => inner.CreateEntriesAsync(entries, cancellationToken);
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => inner.UpdateEntryAsync(entry, expectedRevision, cancellationToken);
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => inner.DeleteEntryAsync(entryId, expectedRevision, cancellationToken);
    }

    private sealed class FailFirstSecurityMetadataRepository(IVaultRepository inner) : IVaultRepository
    {
        private int _fail = 1;
        public Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _fail, 0) == 1) throw new IOException("Synthetic metadata commit failure.");
            return inner.ReplaceSecurityMetadataAsync(metadata, cancellationToken);
        }
        public Task ReplaceSecurityMetadataAsync(VaultSecurityMetadata metadata, VaultAccess access, CancellationToken cancellationToken = default)
            => inner.ReplaceSecurityMetadataAsync(metadata, access, cancellationToken);
        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) => inner.CreateAsync(header, cancellationToken);
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => inner.ReadHeaderAsync(cancellationToken);
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => inner.UpdateHeaderAsync(header, cancellationToken);
        public Task<VaultSecurityMetadata?> ReadSecurityMetadataAsync(Guid vaultId, CancellationToken cancellationToken = default) => inner.ReadSecurityMetadataAsync(vaultId, cancellationToken);
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => inner.ReadEntriesAsync(cancellationToken);
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => inner.ReadEntryAsync(entryId, cancellationToken);
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => inner.CreateEntryAsync(entry, cancellationToken);
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => inner.CreateEntriesAsync(entries, cancellationToken);
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => inner.UpdateEntryAsync(entry, expectedRevision, cancellationToken);
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => inner.DeleteEntryAsync(entryId, expectedRevision, cancellationToken);
    }

    private static async Task<(string? RecoveryKey, Exception? Failure)> CaptureRecoveryAttemptAsync(
        MfaVaultService creation, ReadOnlyMemory<byte> password)
    {
        try { return (await creation.CreateWithRecoveryAsync(password), null); }
        catch (Exception exception) { return (null, exception); }
    }

    private sealed class CompatibilityTestDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            var material = new byte[password.Length + salt.Length];
            var saltBytes = salt.ToArray();
            var info = "synthetic-test"u8.ToArray();
            password.CopyTo(material);
            salt.CopyTo(material.AsSpan(password.Length));
            try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, material, outputLength, saltBytes, info); }
            finally
            {
                CryptographicOperations.ZeroMemory(material);
                CryptographicOperations.ZeroMemory(saltBytes);
                CryptographicOperations.ZeroMemory(info);
            }
        }
    }

    private sealed class BarrierKeyDerivation : IKeyDerivationService
    {
        private TaskCompletionSource? _entered;
        private ManualResetEventSlim? _release;
        private byte[]? _blockedResult;
        private int _blockNext;

        public Task DerivationEntered => _entered?.Task ?? throw new InvalidOperationException("No KDF barrier is configured.");
        public byte[]? BlockedResult => Volatile.Read(ref _blockedResult);

        public void BlockNextDerivation()
        {
            _entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = new ManualResetEventSlim();
            Volatile.Write(ref _blockNext, 1);
        }

        public void ReleaseDerivation() => _release?.Set();

        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            var material = new byte[password.Length + salt.Length];
            var saltBytes = salt.ToArray();
            var info = "synthetic-test"u8.ToArray();
            password.CopyTo(material);
            salt.CopyTo(material.AsSpan(password.Length));
            try
            {
                var result = HKDF.DeriveKey(HashAlgorithmName.SHA256, material, outputLength, saltBytes, info);
                if (Interlocked.Exchange(ref _blockNext, 0) == 1)
                {
                    Volatile.Write(ref _blockedResult, result);
                    _entered!.TrySetResult();
                    var release = _release!;
                    if (!release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Synthetic KDF barrier was not released.");
                    release.Dispose();
                    Interlocked.Exchange(ref _release, null);
                }
                return result;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(material);
                CryptographicOperations.ZeroMemory(saltBytes);
                CryptographicOperations.ZeroMemory(info);
            }
        }
    }

    private sealed class TotpClock : IClock
    {
        private Action? _onNextRead;
        private long _timestamp;
        public DateTimeOffset UtcNow { get; set; } = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);
        public void Advance(TimeSpan duration)
        {
            UtcNow = UtcNow.Add(duration);
            AdvanceMonotonic(duration);
        }
        public void AdvanceMonotonic(TimeSpan duration) => Interlocked.Add(ref _timestamp, duration.Ticks);
        public long GetTimestamp() => Interlocked.Read(ref _timestamp);
        public TimeSpan GetElapsedTime(long timestamp) => TimeSpan.FromTicks(Interlocked.Read(ref _timestamp) - timestamp);
        public void PauseNextRead(Action pause) => Interlocked.Exchange(ref _onNextRead, pause);
        DateTimeOffset IClock.UtcNow
        {
            get
            {
                Interlocked.Exchange(ref _onNextRead, null)?.Invoke();
                return UtcNow;
            }
        }
    }
    private static SqliteVaultRepository Repository(string path) => new(path);

    private async Task<(VaultHeader Header, VaultAccess Access, VaultSecurityService Security)> NewVaultWithSecurityAsync(string path, byte[] password)
    {
        var repository = new SqliteVaultRepository(path);
        var derivation = new Argon2idKeyDerivationService();
        var service = new VaultService(repository, derivation, new AesGcmCryptoService());
        await service.CreateAsync(password);
        var header = await repository.ReadHeaderAsync();
        var access = await service.OpenAsync(password);
        var security = Security(repository);
        await security.CreateAsync(header, derivation.DeriveKey(password, header.Salt, header.KdfParameters, AesGcmCryptoService.KeySize), access.VaultKey.ToArray());
        return (header, access, security);
    }

    private static VaultSecurityService Security(IVaultRepository repository) =>
        new(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService(), new MfaKeyDerivationService(), new RecoveryKeyService());

    private static VaultService Service(string path) =>
        new(new SqliteVaultRepository(path), new Argon2idKeyDerivationService(), new AesGcmCryptoService());

    private string NewPath(string name)
    {
        Directory.CreateDirectory(_directory);
        return Path.Combine(_directory, name);
    }

    private static void DropSecurityTable(string path) => Execute(path, "DROP TABLE IF EXISTS vault_security;");

    private static bool TableExists(string path, string table) =>
        ScalarLong(path, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '" + table + "';") == 1;

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static long ScalarLong(string path, string sql)
    {
        using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static LoginEntry Entry(string name) =>
        new(Guid.Empty, name, "synthetic@example.test", "synthetic-password", "https://example.test", "Synthetic notes", null, [], false, 0);

    public void Dispose()
    {
        // As ligações do repositório ficam na pool do SQLite e seguram o ficheiro; sem isto
        // a limpeza falha por o ficheiro estar em uso.
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }
}
