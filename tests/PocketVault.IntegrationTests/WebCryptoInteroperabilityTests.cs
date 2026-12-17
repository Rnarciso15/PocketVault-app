// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Frozen synthetic reference vector for the Desktop/Web cryptographic contract
/// defined by ADR-0025.
/// </summary>
public sealed class WebCryptoInteroperabilityTests
{
    [Fact]
    public void DesktopMatchesFrozenShortPasswordReferenceVector()
    {
        var password = Encoding.UTF8.GetBytes("abc");

        var salt = Convert.FromHexString(
            "000102030405060708090A0B0C0D0E0F");

        var expectedPasswordUtf8 = Convert.FromHexString(
            "616263");

        var expectedMasterKey = Convert.FromHexString(
            "BCC241EAA9C32A78F9559D784508C842" +
            "78714ADAAA982EF4D80E827C7B347F4E");

        byte[]? masterKey = null;

        try
        {
            Assert.Equal(expectedPasswordUtf8, password);

            var derivation = new Argon2idKeyDerivationService();

            masterKey = derivation.DeriveKey(
                password,
                salt,
                KdfParameters.Recommended,
                AesGcmCryptoService.KeySize);

            Assert.Equal(expectedMasterKey, masterKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(expectedPasswordUtf8);
            CryptographicOperations.ZeroMemory(expectedMasterKey);

            if (masterKey is not null)
                CryptographicOperations.ZeroMemory(masterKey);
        }
    }

    [Fact]
    public void DesktopMatchesFrozenWrappedVekReferenceVector()
    {
        var password = Encoding.UTF8.GetBytes("Pásswörd-€-synthetic");

        var salt = Convert.FromHexString(
            "000102030405060708090A0B0C0D0E0F");

        var vek = Convert.FromHexString(
            "202122232425262728292A2B2C2D2E2F" +
            "303132333435363738393A3B3C3D3E3F");

        var nonce = Convert.FromHexString(
            "404142434445464748494A4B");

        var expectedPasswordUtf8 = Convert.FromHexString(
            "50C3A1737377C3B672642DE282AC2D73796E746865746963");

        var expectedMasterKey = Convert.FromHexString(
            "9A9144CB8221C06D7D1527B3DBC876E6" +
            "2B16C6AF7C5B3C5C8876076D50FA290A");

        var expectedHeaderAad = Convert.FromHexString(
            "50564843020000000100112233445566778899AABBCCDDEEFF" +
            "01000400000000000300000004000102030405060708090A0B0C0D0E0F01");

        var expectedEnvelopeAad = Convert.FromHexString(
            "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
            "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
            "00112233445566778899AABBCCDDEEFF" +
            "50564843020000000100112233445566778899AABBCCDDEEFF" +
            "01000400000000000300000004000102030405060708090A0B0C0D0E0F01");

        var expectedCiphertext = Convert.FromHexString(
            "2FE745EB383388FB1C4F5557459357C6" +
            "99AB29F575EE6B1176389C0038457C2B");

        var expectedTag = Convert.FromHexString(
            "F744CD077DECC7A248453DBAC0057FF0");

        var expectedSerialized = Convert.FromHexString(
            "50564C5402010100102132435465768798A9BACBDCEDFE0F" +
            "0000000100112233445566778899AABBCCDDEEFF0C1000000020" +
            "00112233445566778899AABBCCDDEEFF" +
            "404142434445464748494A4B" +
            "2FE745EB383388FB1C4F5557459357C699AB29F575EE6B1176389C0038457C2B" +
            "F744CD077DECC7A248453DBAC0057FF0");

        byte[]? masterKey = null;
        byte[]? headerAad = null;
        byte[]? envelopeAad = null;
        byte[]? ciphertext = null;
        byte[]? tag = null;
        byte[]? serialized = null;
        byte[]? unwrapped = null;

        try
        {
            Assert.Equal(expectedPasswordUtf8, password);

            var vaultId = Guid.Parse(
                "00112233-4455-6677-8899-aabbccddeeff");

            var vaultKeyId = Guid.Parse(
                "10213243-5465-7687-98a9-bacbdcedfe0f");

            var parameters = KdfParameters.Recommended;

            var provisionalHeader = new VaultHeader(
                CryptoEnvelope.CurrentVersion,
                VaultHeaderContextCodec.NewVaultSchemaVersion,
                vaultId,
                KdfAlgorithm.Argon2id,
                parameters,
                salt,
                vaultKeyId,
                [1]);

            headerAad = VaultHeaderContextCodec.Create(provisionalHeader);

            Assert.Equal(expectedHeaderAad, headerAad);

            var context = new EnvelopeContext(
                EnvelopePurpose.WrappedVaultKey,
                vaultKeyId,
                VaultEnvelopeBinding.Version,
                vaultId,
                vaultId);

            var derivation = new Argon2idKeyDerivationService();

            masterKey = derivation.DeriveKey(
                password,
                salt,
                parameters,
                AesGcmCryptoService.KeySize);

            Assert.Equal(expectedMasterKey, masterKey);

            ciphertext = new byte[vek.Length];
            tag = new byte[AesGcmCryptoService.TagSize];

            envelopeAad = CryptoEnvelopeCodec.CreateAssociatedData(
                CryptoEnvelope.CurrentVersion,
                EncryptionAlgorithm.Aes256Gcm,
                context,
                vek.Length,
                headerAad);

            Assert.Equal(expectedEnvelopeAad, envelopeAad);

            using (var aes = new AesGcm(
                masterKey,
                AesGcmCryptoService.TagSize))
            {
                aes.Encrypt(
                    nonce,
                    vek,
                    ciphertext,
                    tag,
                    envelopeAad);
            }

            Assert.Equal(expectedCiphertext, ciphertext);
            Assert.Equal(expectedTag, tag);

            var envelope = new CryptoEnvelope(
                CryptoEnvelope.CurrentVersion,
                EncryptionAlgorithm.Aes256Gcm,
                context,
                nonce,
                ciphertext,
                tag);

            serialized = CryptoEnvelopeCodec.Serialize(envelope);

            Assert.Equal(expectedSerialized, serialized);

            var decoded = CryptoEnvelopeCodec.Deserialize(
                expectedSerialized,
                vaultId);

            Assert.Equal(VaultEnvelopeBinding.Version, decoded.Context.SchemaVersion);
            Assert.Equal(vaultId, decoded.Context.RecordId);
            Assert.Equal(vaultId, decoded.Context.VaultId);
            Assert.Equal(vaultKeyId, decoded.Context.KeyId);
            Assert.Equal(EnvelopePurpose.WrappedVaultKey, decoded.Context.Purpose);

            var crypto = new AesGcmCryptoService();

            unwrapped = crypto.Decrypt(
                decoded,
                masterKey,
                headerAad);

            Assert.Equal(vek, unwrapped);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(vek);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(expectedPasswordUtf8);
            CryptographicOperations.ZeroMemory(expectedMasterKey);
            CryptographicOperations.ZeroMemory(expectedHeaderAad);
            CryptographicOperations.ZeroMemory(expectedEnvelopeAad);
            CryptographicOperations.ZeroMemory(expectedCiphertext);
            CryptographicOperations.ZeroMemory(expectedTag);
            CryptographicOperations.ZeroMemory(expectedSerialized);

            if (masterKey is not null)
                CryptographicOperations.ZeroMemory(masterKey);

            if (headerAad is not null)
                CryptographicOperations.ZeroMemory(headerAad);

            if (envelopeAad is not null)
                CryptographicOperations.ZeroMemory(envelopeAad);

            if (ciphertext is not null)
                CryptographicOperations.ZeroMemory(ciphertext);

            if (tag is not null)
                CryptographicOperations.ZeroMemory(tag);

            if (serialized is not null)
                CryptographicOperations.ZeroMemory(serialized);

            if (unwrapped is not null)
                CryptographicOperations.ZeroMemory(unwrapped);
        }
    }
}
