// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using Xunit;

namespace PocketVault.UnitTests;

public sealed class HpkeP256Tests
{
    // RFC 9180, Apêndice A.3.1 (DHKEM(P-256, HKDF-SHA256), HKDF-SHA256, AES-128-GCM), modo base, sequência 0.
    private static readonly byte[] Info = Convert.FromHexString("4f6465206f6e2061204772656369616e2055726e");
    private static readonly byte[] SkEm = Convert.FromHexString("4995788ef4b9d6132b249ce59a77281493eb39af373d236a1fe415cb0c2d7beb");
    private static readonly byte[] PkEm = Convert.FromHexString("04a92719c6195d5085104f469a8b9814d5838ff72b60501e2c4466e5e67b325ac98536d7b61a1af4b78e5b7f951c0900be863c403ce65c9bfcb9382657222d18c4");
    private static readonly byte[] SkRm = Convert.FromHexString("f3ce7fdae57e1a310d87f1ebbde6f328be0a99cdbcadf4d6589cf29de4b8ffd2");
    private static readonly byte[] PkRm = Convert.FromHexString("04fe8c19ce0905191ebc298a9245792531f26f0cece2460639e8bc39cb7f706a826a779b4cf969b8a0e539c7f62fb3d30ad6aa8f80e30f1d128aafd68a2ce72ea0");
    private static readonly byte[] Pt = Convert.FromHexString("4265617574792069732074727574682c20747275746820626561757479");
    private static readonly byte[] Aad = Convert.FromHexString("436f756e742d30");
    private static readonly byte[] Ct = Convert.FromHexString("5ad590bb8baa577f8619db35a36311226a896e7342a6d836d8b7bcd2f20b6c7f9076ac232e3ab2523f39513434");

    [Fact]
    public void Seal_reproduces_the_rfc_9180_vector()
    {
        var sealedBytes = HpkeP256.SealWithEphemeral(SkEm, PkEm, PkRm, Info, Aad, Pt, out var enc, aes256: false);
        Assert.Equal(PkEm, enc);
        Assert.Equal(Ct, sealedBytes);
    }

    [Fact]
    public void Open_reproduces_the_rfc_9180_vector() =>
        Assert.Equal(Pt, HpkeP256.Open(SkRm, PkRm, PkEm, Info, Aad, Ct, aes256: false));

    [Fact]
    public void Aes256_round_trip_binds_info_and_aad_and_the_recipient()
    {
        var (sk, pk) = HpkeP256.GenerateKeyPair();
        var message = "synthetic item key"u8.ToArray();
        var ciphertext = HpkeP256.Seal(pk, "share-1"u8, "aad-1"u8, message, out var enc);
        Assert.Equal(message, HpkeP256.Open(sk, pk, enc, "share-1"u8, "aad-1"u8, ciphertext));
        Assert.ThrowsAny<CryptographicException>(() => HpkeP256.Open(sk, pk, enc, "share-2"u8, "aad-1"u8, ciphertext));
        Assert.ThrowsAny<CryptographicException>(() => HpkeP256.Open(sk, pk, enc, "share-1"u8, "aad-2"u8, ciphertext));
        var (otherSk, otherPk) = HpkeP256.GenerateKeyPair();
        Assert.ThrowsAny<CryptographicException>(() => HpkeP256.Open(otherSk, otherPk, enc, "share-1"u8, "aad-1"u8, ciphertext));
        var tampered = (byte[])ciphertext.Clone(); tampered[0] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => HpkeP256.Open(sk, pk, enc, "share-1"u8, "aad-1"u8, tampered));
    }

    [Fact]
    public void Each_seal_uses_a_fresh_ephemeral_key()
    {
        var (_, pk) = HpkeP256.GenerateKeyPair();
        HpkeP256.Seal(pk, [], [], "x"u8, out var first);
        HpkeP256.Seal(pk, [], [], "x"u8, out var second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void A_malformed_public_key_is_refused() =>
        Assert.Throws<CryptographicException>(() => HpkeP256.Seal(new byte[65], [], [], "x"u8, out _));
}
