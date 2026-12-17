// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;

namespace PocketVault.UnitTests;

public sealed class RecoveryKitFormatTests
{
    [Fact]
    public void DescriptorRoundTripsWithFixedSizeAndCanonicalAssociatedData()
    {
        var record = NewRecord();
        var encoded = RecoveryKitCodec.Serialize(record);
        try
        {
            Assert.Equal(191, encoded.Length);
            var parsed = RecoveryKitCodec.Deserialize(encoded);
            Assert.Equal(record.Version, parsed.Version);
            Assert.Equal(record.VaultId, parsed.VaultId);
            Assert.Equal(record.VaultKeyId, parsed.VaultKeyId);
            Assert.Equal(record.RecoveryId, parsed.RecoveryId);
            Assert.Equal(record.Generation, parsed.Generation);
            Assert.Equal(record.WrappedVaultKey, parsed.WrappedVaultKey);

            var aad = RecoveryKitCodec.CreateAssociatedData(record);
            Assert.Equal(61, aad.Length);
            Assert.Equal(encoded.AsSpan(0, aad.Length).ToArray(), aad);
            CryptographicOperations.ZeroMemory(aad);
        }
        finally { CryptographicOperations.ZeroMemory(encoded); }
    }

    [Fact]
    public void RejectsTruncationTrailingBytesAndUnknownVersion()
    {
        var encoded = RecoveryKitCodec.Serialize(NewRecord());
        try
        {
            Assert.Throws<VaultFormatException>(() => RecoveryKitCodec.Deserialize(encoded.AsSpan(0, 190)));
            Assert.Throws<VaultFormatException>(() => RecoveryKitCodec.Deserialize([.. encoded, 0]));
            var unknown = encoded.ToArray();
            unknown[4] = 2;
            Assert.Throws<VaultFormatException>(() => RecoveryKitCodec.Deserialize(unknown));
            CryptographicOperations.ZeroMemory(unknown);
        }
        finally { CryptographicOperations.ZeroMemory(encoded); }
    }

    [Fact]
    public void RejectsGenerationOutsideDatabaseRangeAndUnexpectedEnvelopeLength()
    {
        var record = NewRecord();
        Assert.Throws<VaultFormatException>(() => RecoveryKitCodec.Serialize(record with { Generation = 0 }));
        Assert.Throws<VaultFormatException>(() => RecoveryKitCodec.Serialize(record with { Generation = (ulong)long.MaxValue + 1 }));
        Assert.Throws<VaultFormatException>(() => RecoveryKitCodec.Serialize(record with { WrappedVaultKey = new byte[125] }));
    }

    [Fact]
    public void RecordCopiesCiphertextAtConstructionReadAndWithReplacement()
    {
        var supplied = new byte[126];
        supplied[0] = 1;
        var record = new RecoveryKitRecord(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, supplied);
        supplied[0] = 2;
        var read = record.WrappedVaultKey;
        read[0] = 3;

        Assert.Equal(1, record.WrappedVaultKey[0]);
        var replacement = Enumerable.Repeat((byte)4, 126).ToArray();
        var updated = record with { WrappedVaultKey = replacement };
        replacement[0] = 5;
        Assert.Equal(4, updated.WrappedVaultKey[0]);
        Assert.Equal(1, record.WrappedVaultKey[0]);
    }

    private static RecoveryKitRecord NewRecord()
        => new(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, new byte[126]);
}
