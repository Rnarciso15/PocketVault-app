// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Security;

namespace PocketVault.UnitTests;

public sealed class MfaSecurityTests
{
    [Fact]
    public void RecoveryKeyFormattingProducesGroupedNonSecretRepresentation()
    {
        var service = new RecoveryKeyService();
        var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

        var formatted = service.Format(key);

        Assert.DoesNotContain("=", formatted);
        Assert.All(formatted.Split('-'), group => Assert.InRange(group.Length, 1, 4));
    }

    [Fact]
    public void DeviceTrustExpiresAndCanBeRevoked()
    {
        var store = new InMemoryDeviceTrustStore();
        var vaultId = Guid.NewGuid();
        var issued = DateTimeOffset.UtcNow;
        store.Grant(vaultId, issued, TimeSpan.FromHours(5));

        Assert.True(store.IsTrusted(vaultId, issued.AddHours(4).AddMinutes(59)));
        Assert.False(store.IsTrusted(vaultId, issued.AddHours(5)));

        store.Grant(vaultId, issued, TimeSpan.FromHours(5));
        store.Revoke();
        Assert.False(store.IsTrusted(vaultId, issued));
    }

    [Fact]
    public async Task LegacySeparateTrustAndMonotonicWritesExposeIntermediateExpiry()
    {
        // Modelo determinístico do antigo RememberVerification: primeiro Grant (UTC), depois
        // o timestamp monotónico. Não altera nem injeta falhas no serviço de produção.
        var store = new InMemoryDeviceTrustStore();
        var vaultId = Guid.NewGuid();
        var lifetime = TimeSpan.FromHours(5);
        var issuedUtc = new DateTimeOffset(2026, 10, 24, 8, 0, 0, TimeSpan.Zero);
        var nowUtc = issuedUtc;
        var elapsedSinceMonotonicIssue = TimeSpan.Zero;
        store.Grant(vaultId, issuedUtc, lifetime);

        nowUtc += lifetime;
        elapsedSinceMonotonicIssue = lifetime;
        Assert.True(!store.IsTrusted(vaultId, nowUtc) || elapsedSinceMonotonicIssue >= lifetime);

        var trustWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowMonotonicWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renewal = Task.Run(async () =>
        {
            store.Grant(vaultId, nowUtc, lifetime);
            trustWritten.TrySetResult();
            await allowMonotonicWrite.Task;
            elapsedSinceMonotonicIssue = TimeSpan.Zero;
        });

        await trustWritten.Task.WaitAsync(TimeSpan.FromSeconds(3));
        // O grant UTC já é novo, mas o timestamp antigo ainda parece ter cinco horas.
        Assert.True(!store.IsTrusted(vaultId, nowUtc) || elapsedSinceMonotonicIssue >= lifetime);

        allowMonotonicWrite.TrySetResult();
        await renewal.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(!store.IsTrusted(vaultId, nowUtc) || elapsedSinceMonotonicIssue >= lifetime);
    }

    [Fact]
    public void RecoveryEnvelopeKeyDependsOnBothFactors()
    {
        var service = new MfaKeyDerivationService();
        var vaultId = Guid.NewGuid();
        var passwordKey = RandomNumberGenerator.GetBytes(32);
        var recoveryKey = RandomNumberGenerator.GetBytes(32);
        var recoverySalt = RandomNumberGenerator.GetBytes(16);
        var recoveryDerived = new RecoveryKeyService().DeriveKey(recoveryKey, recoverySalt, vaultId);

        var expected = service.DeriveRecoveryEnvelopeKey(passwordKey, recoveryDerived, vaultId);
        var otherPassword = service.DeriveRecoveryEnvelopeKey(RandomNumberGenerator.GetBytes(32), recoveryDerived, vaultId);
        var otherRecovery = service.DeriveRecoveryEnvelopeKey(passwordKey, RandomNumberGenerator.GetBytes(32), vaultId);

        Assert.Equal(32, expected.Length);
        Assert.False(expected.SequenceEqual(otherPassword));
        Assert.False(expected.SequenceEqual(otherRecovery));
    }

    [Fact]
    public void RecoveryKeyDerivationOutputsRemainCompatible()
    {
        var vaultId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var recoveryKey = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        var salt = Enumerable.Range(16, 16).Select(value => (byte)value).ToArray();
        var passwordKey = Enumerable.Range(32, 32).Select(value => (byte)value).ToArray();
        byte[]? recoveryServiceKey = null;
        byte[]? recoveryDerivedKey = null;
        byte[]? envelopeKey = null;
        byte[]? expectedRecoveryServiceKey = null;
        byte[]? expectedRecoveryDerivedKey = null;
        byte[]? expectedEnvelopeKey = null;
        try
        {
            recoveryServiceKey = new RecoveryKeyService().DeriveKey(recoveryKey, salt, vaultId);
            var derivation = new MfaKeyDerivationService();
            recoveryDerivedKey = derivation.DeriveRecoveryKey(recoveryKey, salt, vaultId);
            envelopeKey = derivation.DeriveRecoveryEnvelopeKey(passwordKey, recoveryDerivedKey, vaultId);
            expectedRecoveryServiceKey = Convert.FromHexString("36EEDC48371C22F2615006503FBCF70B5F48FF6E5DD4D640F680B243C46605D2");
            expectedRecoveryDerivedKey = Convert.FromHexString("E29A640DC31B842C0CF2CD21F81F15F28B1D70B6DFCC75AA2472E3C06A898220");
            expectedEnvelopeKey = Convert.FromHexString("56648D0C9338BC2EC73CBDF9D2095214D2E86EDCCF77BD80F0FE2BACDE64F3F0");

            Assert.True(CryptographicOperations.FixedTimeEquals(recoveryServiceKey, expectedRecoveryServiceKey), "Recovery-key output changed.");
            Assert.True(CryptographicOperations.FixedTimeEquals(recoveryDerivedKey, expectedRecoveryDerivedKey), "Derived recovery-key output changed.");
            Assert.True(CryptographicOperations.FixedTimeEquals(envelopeKey, expectedEnvelopeKey), "Recovery-envelope output changed.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveryKey);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(passwordKey);
            if (recoveryServiceKey is not null) CryptographicOperations.ZeroMemory(recoveryServiceKey);
            if (recoveryDerivedKey is not null) CryptographicOperations.ZeroMemory(recoveryDerivedKey);
            if (envelopeKey is not null) CryptographicOperations.ZeroMemory(envelopeKey);
            if (expectedRecoveryServiceKey is not null) CryptographicOperations.ZeroMemory(expectedRecoveryServiceKey);
            if (expectedRecoveryDerivedKey is not null) CryptographicOperations.ZeroMemory(expectedRecoveryDerivedKey);
            if (expectedEnvelopeKey is not null) CryptographicOperations.ZeroMemory(expectedEnvelopeKey);
        }
    }
}
