// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Frozen synthetic reference vector for a Desktop-encrypted vault entry
/// consumed by the future browser client.
/// </summary>
public sealed class WebEntryCryptoInteroperabilityTests
{
    [Fact]
    public void DesktopMatchesFrozenVaultEntryReferenceVector()
    {
        var vaultId =
            Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

        var vaultKeyId =
            Guid.Parse("10213243-5465-7687-98a9-bacbdcedfe0f");

        var entryId =
            Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00");

        var vek = Convert.FromHexString(
            "202122232425262728292A2B2C2D2E2F" +
            "303132333435363738393A3B3C3D3E3F");

        var nonce = Convert.FromHexString(
            "505152535455565758595A5B");

        var expectedPayload =
            Convert.FromHexString("7B226964223A2231313232333334342D353536362D373738382D393961612D626263636464656566663030222C226E616D65223A2242726F7773657220696E7465726F7065726162696C697479222C22757365726E616D65223A2273796E746865746963406578616D706C652E74657374222C2270617373776F7264223A2253796E7468657469632D50617373776F72642D31323321222C2275726C223A2268747470733A2F2F6578616D706C652E74657374222C226E6F746573223A22506F636B65745661756C742062726F7773657220696E7465726F7065726162696C6974792066697874757265222C2263617465676F7279223A22496E7465726F70222C2274616773223A5B2262726F77736572222C2273796E746865746963225D2C2269734661766F72697465223A747275652C22706164223A222020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020202020227D");

        var expectedAad =
            Convert.FromHexString("50564C5402020100102132435465768798A9BACBDCEDFE0F00000001112233445566778899AABBCCDDEEFF000C100000020000112233445566778899AABBCCDDEEFF");

        var expectedCiphertext =
            Convert.FromHexString("CA82C1761315553C053D38295E3DB782E9D9790955C14E389AD1E163D16B0D5B83A525BC0244DC1443A25C64C3E1C1BB963518745178B85D2CD86C526EA61B21CF0F6D84A5705DD9B5CA4DEC9EDA1CEB9A6991906D6C5DCCA6211A617051A3186D8C071822E4C8CBE4D8B4807C2A7D95A215900CB26F58BB14D980DE1C6B0B0F5248484F3578EB2C1CAA95B56836EBCA24FA1A6DCFE0BD4770ECCE2C3E5B79673506B02CB1CDD98540F94F98E0A65E8BEBA6AC6B739D8DDBE98219793FAF76EAE13FE0BEA37E007359E6B77472FC3DCCAE7B2C52C3553EFFBF582ED56DA9F7CB96AB64A665DAE2A9228112E5A821295626399B3CB5B24E58F1B8ED66ABB582862467D6925026AE18E2550A88935DAC280E32F8C6510C0506BF972D434EE01EE2EEE21DFB4691CC49A9BB953EC0ACA64CCCB060E2D9175705D55B5E74EBAF7AD232C2C12C333440B68472E12C57AAF2D397AE2EF2DE295BBA62926D03C6C73BE9097B87E8D12C7A9A622597D3BBD22A5E5DF8C099A53D63B664DEE36E879BE09481DB5E8A329E0DB00B33DDD9093C774F31AA79041AA6B44C2BCBA47E58E2A98CDD3502EFCD79C37ED60513E5B92909E1A87862B570CDA62AB7691B3535264E884D8446F632440E04DDE74D7654675E280969FF0D05C609AC3BCDADA30992AE9B29EAD3B4557534633034662904A66EEFD96E164D01B8BC3F3A5CF1D1F03E4338");

        var expectedTag =
            Convert.FromHexString("157FDDCB80A001E2A50714401F3962DC");

        var expectedSerialized =
            Convert.FromHexString("50564C5402020100102132435465768798A9BACBDCEDFE0F00000001112233445566778899AABBCCDDEEFF000C100000020000112233445566778899AABBCCDDEEFF505152535455565758595A5BCA82C1761315553C053D38295E3DB782E9D9790955C14E389AD1E163D16B0D5B83A525BC0244DC1443A25C64C3E1C1BB963518745178B85D2CD86C526EA61B21CF0F6D84A5705DD9B5CA4DEC9EDA1CEB9A6991906D6C5DCCA6211A617051A3186D8C071822E4C8CBE4D8B4807C2A7D95A215900CB26F58BB14D980DE1C6B0B0F5248484F3578EB2C1CAA95B56836EBCA24FA1A6DCFE0BD4770ECCE2C3E5B79673506B02CB1CDD98540F94F98E0A65E8BEBA6AC6B739D8DDBE98219793FAF76EAE13FE0BEA37E007359E6B77472FC3DCCAE7B2C52C3553EFFBF582ED56DA9F7CB96AB64A665DAE2A9228112E5A821295626399B3CB5B24E58F1B8ED66ABB582862467D6925026AE18E2550A88935DAC280E32F8C6510C0506BF972D434EE01EE2EEE21DFB4691CC49A9BB953EC0ACA64CCCB060E2D9175705D55B5E74EBAF7AD232C2C12C333440B68472E12C57AAF2D397AE2EF2DE295BBA62926D03C6C73BE9097B87E8D12C7A9A622597D3BBD22A5E5DF8C099A53D63B664DEE36E879BE09481DB5E8A329E0DB00B33DDD9093C774F31AA79041AA6B44C2BCBA47E58E2A98CDD3502EFCD79C37ED60513E5B92909E1A87862B570CDA62AB7691B3535264E884D8446F632440E04DDE74D7654675E280969FF0D05C609AC3BCDADA30992AE9B29EAD3B4557534633034662904A66EEFD96E164D01B8BC3F3A5CF1D1F03E4338157FDDCB80A001E2A50714401F3962DC");

        byte[]? aad = null;
        byte[]? ciphertext = null;
        byte[]? tag = null;
        byte[]? serialized = null;
        byte[]? plaintext = null;

        try
        {
            Assert.Equal(512, expectedPayload.Length);
            Assert.Equal(66, expectedAad.Length);
            Assert.Equal(512, expectedCiphertext.Length);
            Assert.Equal(16, expectedTag.Length);
            Assert.Equal(606, expectedSerialized.Length);

            var context = new EnvelopeContext(
                EnvelopePurpose.VaultEntry,
                vaultKeyId,
                VaultEnvelopeBinding.Version,
                entryId,
                vaultId);

            aad = CryptoEnvelopeCodec.CreateAssociatedData(
                CryptoEnvelope.CurrentVersion,
                EncryptionAlgorithm.Aes256Gcm,
                context,
                expectedPayload.Length);

            Assert.Equal(expectedAad, aad);

            ciphertext = new byte[expectedPayload.Length];
            tag = new byte[AesGcmCryptoService.TagSize];

            using (var aes = new AesGcm(
                vek,
                AesGcmCryptoService.TagSize))
            {
                aes.Encrypt(
                    nonce,
                    expectedPayload,
                    ciphertext,
                    tag,
                    aad);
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

            Assert.Equal(
                EnvelopePurpose.VaultEntry,
                decoded.Context.Purpose);

            Assert.Equal(
                VaultEnvelopeBinding.Version,
                decoded.Context.SchemaVersion);

            Assert.Equal(vaultKeyId, decoded.Context.KeyId);
            Assert.Equal(entryId, decoded.Context.RecordId);
            Assert.Equal(vaultId, decoded.Context.VaultId);

            var crypto = new AesGcmCryptoService();

            plaintext = crypto.Decrypt(
                decoded,
                vek);

            Assert.Equal(expectedPayload, plaintext);

            using var json = JsonDocument.Parse(plaintext);
            var root = json.RootElement;

            Assert.Equal(
                entryId.ToString("D"),
                root.GetProperty("id").GetString());

            Assert.Equal(
                "Browser interoperability",
                root.GetProperty("name").GetString());

            Assert.Equal(
                "synthetic@example.test",
                root.GetProperty("username").GetString());

            Assert.Equal(
                "Synthetic-Password-123!",
                root.GetProperty("password").GetString());

            Assert.Equal(
                "https://example.test",
                root.GetProperty("url").GetString());

            Assert.Equal(
                "PocketVault browser interoperability fixture",
                root.GetProperty("notes").GetString());

            Assert.Equal(
                "Interop",
                root.GetProperty("category").GetString());

            var tags = root
                .GetProperty("tags")
                .EnumerateArray()
                .Select(item => item.GetString())
                .ToArray();

            Assert.Equal(
                new[] { "browser", "synthetic" },
                tags);

            Assert.True(
                root.GetProperty("isFavorite").GetBoolean());

            Assert.True(
                root.TryGetProperty("pad", out var pad));

            Assert.False(
                string.IsNullOrEmpty(pad.GetString()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vek);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(expectedPayload);
            CryptographicOperations.ZeroMemory(expectedAad);
            CryptographicOperations.ZeroMemory(expectedCiphertext);
            CryptographicOperations.ZeroMemory(expectedTag);
            CryptographicOperations.ZeroMemory(expectedSerialized);

            if (aad is not null)
                CryptographicOperations.ZeroMemory(aad);

            if (ciphertext is not null)
                CryptographicOperations.ZeroMemory(ciphertext);

            if (tag is not null)
                CryptographicOperations.ZeroMemory(tag);

            if (serialized is not null)
                CryptographicOperations.ZeroMemory(serialized);

            if (plaintext is not null)
                CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
