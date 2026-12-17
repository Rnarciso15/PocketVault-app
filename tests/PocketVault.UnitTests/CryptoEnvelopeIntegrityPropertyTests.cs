// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.UnitTests;

/// <summary>
/// Propriedades de integridade do envelope do cofre (Fase D do plano de análises, 2026-12-16): em vez de exemplos isolados,
/// percorre-se cada posição/tamanho. Só dados sintéticos e chaves geradas por teste; nada aqui altera o formato nem a criptografia.
/// </summary>
public sealed class CryptoEnvelopeIntegrityPropertyTests
{
    private readonly AesGcmCryptoService _crypto = new();
    private static readonly EnvelopeContext Context = new(EnvelopePurpose.VaultEntry, Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid());

    private static bool Rejected(Func<byte[]> attempt)
    {
        try { var plain = attempt(); CryptographicOperations.ZeroMemory(plain); return false; }
        catch (Exception ex) when (ex is VaultAuthenticationException or VaultFormatException) { return true; }
    }

    private byte[] OpenEncoded(byte[] encoded, byte[] key) => _crypto.Decrypt(CryptoEnvelopeCodec.Deserialize(encoded, Context.VaultId), key);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(255)]
    [InlineData(4096)]
    [InlineData(65537)]
    public void Every_plaintext_size_round_trips(int size)
    {
        var key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        var plaintext = RandomNumberGenerator.GetBytes(size);
        var encoded = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(plaintext, key, Context));
        Assert.Equal(plaintext, OpenEncoded(encoded, key));
    }

    [Fact]
    public void Flipping_any_single_bit_of_the_serialized_envelope_is_rejected()
    {
        var key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        var encoded = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(RandomNumberGenerator.GetBytes(48), key, Context));
        var accepted = new List<string>();
        for (var index = 0; index < encoded.Length; index++)
            for (var bit = 0; bit < 8; bit++)
            {
                var mutated = (byte[])encoded.Clone();
                mutated[index] ^= (byte)(1 << bit);
                if (!Rejected(() => OpenEncoded(mutated, key))) accepted.Add($"byte {index} bit {bit}");
            }
        Assert.True(accepted.Count == 0, "Mutações aceites: " + string.Join(", ", accepted));
    }

    [Fact]
    public void Truncating_or_extending_the_serialized_envelope_is_rejected_at_every_length()
    {
        var key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        var encoded = CryptoEnvelopeCodec.Serialize(_crypto.Encrypt(RandomNumberGenerator.GetBytes(40), key, Context));
        for (var length = 0; length < encoded.Length; length++)
        {
            var truncated = encoded[..length];
            Assert.True(Rejected(() => OpenEncoded(truncated, key)), $"Truncado a {length} bytes foi aceite.");
        }
        foreach (var extra in new[] { 1, 16, 1024 })
        {
            var extended = encoded.Concat(RandomNumberGenerator.GetBytes(extra)).ToArray();
            Assert.True(Rejected(() => OpenEncoded(extended, key)), $"Prolongado em {extra} bytes foi aceite.");
        }
    }

    [Fact]
    public void A_different_key_vault_or_associated_data_never_opens_the_envelope()
    {
        var key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        var envelope = _crypto.Encrypt("synthetic"u8, key, Context, "binding-a"u8);
        Assert.True(Rejected(() => _crypto.Decrypt(envelope, RandomNumberGenerator.GetBytes(CryptoSizes.KeySize), "binding-a"u8)));
        Assert.True(Rejected(() => _crypto.Decrypt(envelope, key, "binding-b"u8)));
        Assert.True(Rejected(() => _crypto.Decrypt(envelope, key)));
        var encoded = CryptoEnvelopeCodec.Serialize(envelope);
        Assert.True(Rejected(() => _crypto.Decrypt(CryptoEnvelopeCodec.Deserialize(encoded, Guid.NewGuid()), key, "binding-a"u8)));
        Assert.Equal("synthetic"u8.ToArray(), _crypto.Decrypt(envelope, key, "binding-a"u8));
    }

    [Fact]
    public void Nonces_never_repeat_across_many_encryptions_with_the_same_key()
    {
        var key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        var nonces = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 20_000; i++)
            Assert.True(nonces.Add(Convert.ToHexString(_crypto.Encrypt("x"u8, key, Context).Nonce.Span)), $"Nonce repetido na iteração {i}.");
    }

    [Fact]
    public void Keys_of_the_wrong_length_are_refused_before_any_work()
    {
        foreach (var length in new[] { 0, 16, 24, 31, 33, 64 })
            Assert.Throws<ArgumentException>(() => _crypto.Encrypt("x"u8, new byte[length], Context));
    }
}
