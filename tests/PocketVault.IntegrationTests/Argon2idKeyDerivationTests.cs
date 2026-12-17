// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Konscious.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.IntegrationTests;

public sealed class Argon2idKeyDerivationTests
{
    [Fact]
    public void PackageMatchesRfc9106Argon2idVector()
    {
        var password = Enumerable.Repeat((byte)0x01, 32).ToArray();
        var salt = Enumerable.Repeat((byte)0x02, 16).ToArray();
        var secret = Enumerable.Repeat((byte)0x03, 8).ToArray();
        var associatedData = Enumerable.Repeat((byte)0x04, 12).ToArray();
        var expected = Convert.FromHexString("0D640DF58D78766C08C037A34A8B53C9D01EF0452D75B65EB52520E96B01E659");
        byte[]? actual = null;
        try
        {
            using var argon2 = new Argon2id(password)
            {
                Salt = salt,
                KnownSecret = secret,
                AssociatedData = associatedData,
                MemorySize = 32,
                Iterations = 3,
                DegreeOfParallelism = 4
            };
            actual = argon2.GetBytes(32);
            Assert.Equal(expected, actual);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(secret);
            CryptographicOperations.ZeroMemory(associatedData);
            CryptographicOperations.ZeroMemory(expected);
            if (actual is not null) CryptographicOperations.ZeroMemory(actual);
        }
    }

    [Fact]
    public void ReleasingWorkingMemoryKeepsTheLibraryOutputAndHappensOncePerDerivation()
    {
        var releases = 0;
        var service = new Argon2idKeyDerivationService(() => releases++);
        var password = "synthetic master password"u8.ToArray();
        var salt = Enumerable.Repeat((byte)0x05, 16).ToArray();
        var parameters = new KdfParameters(64 * 1024, 3, 4);
        byte[]? derived = null, direct = null;
        try
        {
            derived = service.DeriveKey(password, salt, parameters, 32);
            Assert.Equal(1, releases);

            using (var argon2 = new Argon2id(password.ToArray()) { Salt = salt.ToArray(), MemorySize = parameters.MemoryKiB, Iterations = parameters.Iterations, DegreeOfParallelism = parameters.Parallelism })
                direct = argon2.GetBytes(32);
            Assert.Equal(direct, derived);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            if (derived is not null) CryptographicOperations.ZeroMemory(derived);
            if (direct is not null) CryptographicOperations.ZeroMemory(direct);
        }
    }

    [Fact]
    public void RejectedInputsNeitherDeriveNorRelease()
    {
        var releases = 0;
        var service = new Argon2idKeyDerivationService(() => releases++);
        var password = "synthetic master password"u8.ToArray();
        try
        {
            Assert.Throws<ArgumentException>(() => service.DeriveKey(password, new byte[15], new KdfParameters(64 * 1024, 3, 4), 32));
            Assert.Throws<ArgumentOutOfRangeException>(() => service.DeriveKey(password, new byte[16], new KdfParameters(64 * 1024, 3, 4), 8));
            Assert.Equal(0, releases);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public void SameInputsProduceSameKeyAndDifferentSaltDoesNot()
    {
        var service = new Argon2idKeyDerivationService();
        var password = "synthetic master password"u8.ToArray();
        var salt1 = Enumerable.Repeat((byte)0x02, 16).ToArray();
        var salt2 = Enumerable.Repeat((byte)0x03, 16).ToArray();
        var parameters = new KdfParameters(64 * 1024, 3, 4);
        byte[]? first = null, second = null, third = null;
        try
        {
            first = service.DeriveKey(password, salt1, parameters, 32);
            second = service.DeriveKey(password, salt1, parameters, 32);
            third = service.DeriveKey(password, salt2, parameters, 32);
            Assert.Equal(first, second);
            Assert.NotEqual(first, third);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            if (first is not null) CryptographicOperations.ZeroMemory(first);
            if (second is not null) CryptographicOperations.ZeroMemory(second);
            if (third is not null) CryptographicOperations.ZeroMemory(third);
        }
    }
}
