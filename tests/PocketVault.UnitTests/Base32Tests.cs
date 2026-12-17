// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using PocketVault.Core.Cryptography;

namespace PocketVault.UnitTests;

public sealed class Base32Tests
{
    // RFC 4648 section 10. O enchimento é omitido na saída, como fazem os URIs otpauth.
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void TheSpecificationVectorsEncode(string text, string expected) =>
        Assert.Equal(expected, Base32.Encode(Encoding.ASCII.GetBytes(text)));

    [Theory]
    [InlineData("MY", "f")]
    [InlineData("MZXQ", "fo")]
    [InlineData("MZXW6", "foo")]
    [InlineData("MZXW6YQ", "foob")]
    [InlineData("MZXW6YTB", "fooba")]
    [InlineData("MZXW6YTBOI", "foobar")]
    public void TheSpecificationVectorsDecode(string encoded, string expected)
    {
        Assert.True(Base32.TryDecode(encoded, out var data));
        Assert.Equal(expected, Encoding.ASCII.GetString(data));
    }

    [Theory]
    [InlineData("mzxw6ytboi")]
    [InlineData("MZXW 6YTB OI")]
    [InlineData("MZXW-6YTB-OI")]
    [InlineData("MZXW6YTBOI======")]
    public void TypingItByHandStillWorks(string typed)
    {
        // Recusar um espaço a quem copia o segredo do ecrã seria castigar o caminho manual.
        Assert.True(Base32.TryDecode(typed, out var data));
        Assert.Equal("foobar", Encoding.ASCII.GetString(data));
    }

    [Theory]
    [InlineData("MZXW6YTB1")]
    [InlineData("!!!!")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void RubbishIsRefusedRatherThanDecodedIntoSomethingElse(string? text) =>
        Assert.False(Base32.TryDecode(text, out _));

    [Fact]
    public void PaddingBitsThatAreNotZeroAreRefused()
    {
        // "MZXW6YTBOJ" difere do válido no último símbolo: os bits que sobram deixam de ser
        // zero, o que só acontece se o texto não veio de um codificador válido.
        Assert.False(Base32.TryDecode("MZXW6YTBOJ", out _));
    }

    [Fact]
    public void ASecretSurvivesTheRoundTrip()
    {
        var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(20);

        Assert.True(Base32.TryDecode(Base32.Encode(secret), out var decoded));
        Assert.Equal(secret, decoded);
    }
}
