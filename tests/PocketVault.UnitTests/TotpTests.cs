// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using PocketVault.Core.Cryptography;

namespace PocketVault.UnitTests;

/// <summary>
/// RFC 6238 vectors and the behaviour around them.
/// </summary>
/// <remarks>
/// The seeds are the RFC's own, published as test material. They are not credentials and are
/// deliberately the only "secrets" in this file.
/// </remarks>
public sealed class TotpTests
{
    private static byte[] Seed(int length) =>
        Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("1234567890", 7))[..length]);

    // RFC 6238, Appendix B. T0 = 0, X = 30, eight digits.
    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void TheSha1VectorsFromTheSpecificationMatch(long time, string expected) =>
        Assert.Equal(expected, Totp.Compute(Seed(20), time, new TotpParameters(TotpAlgorithm.Sha1, 8, 30)));

    [Theory]
    [InlineData(59L, "46119246")]
    [InlineData(1111111109L, "68084774")]
    [InlineData(1111111111L, "67062674")]
    [InlineData(1234567890L, "91819424")]
    [InlineData(2000000000L, "90698825")]
    [InlineData(20000000000L, "77737706")]
    public void TheSha256VectorsFromTheSpecificationMatch(long time, string expected) =>
        Assert.Equal(expected, Totp.Compute(Seed(32), time, new TotpParameters(TotpAlgorithm.Sha256, 8, 30)));

    [Theory]
    [InlineData(59L, "90693936")]
    [InlineData(1111111109L, "25091201")]
    [InlineData(1111111111L, "99943326")]
    [InlineData(1234567890L, "93441116")]
    [InlineData(2000000000L, "38618901")]
    [InlineData(20000000000L, "47863826")]
    public void TheSha512VectorsFromTheSpecificationMatch(long time, string expected) =>
        Assert.Equal(expected, Totp.Compute(Seed(64), time, new TotpParameters(TotpAlgorithm.Sha512, 8, 30)));

    [Fact]
    public void ACodeIsAcceptedOneStepEitherSideAndRefusedBeyondThat()
    {
        var secret = Seed(20);
        const long now = 1111111111L;
        var current = Totp.Compute(secret, now);

        Assert.True(Totp.Verify(secret, current, now));
        // O telemóvel e o computador raramente concordam ao segundo, e quem escreve seis
        // dígitos atravessa uma fronteira de vez em quando.
        Assert.True(Totp.Verify(secret, Totp.Compute(secret, now - 30), now));
        Assert.True(Totp.Verify(secret, Totp.Compute(secret, now + 30), now));
        // Alargar a janela multiplica o que um atacante ganha de graça.
        Assert.False(Totp.Verify(secret, Totp.Compute(secret, now - 60), now));
        Assert.False(Totp.Verify(secret, Totp.Compute(secret, now + 60), now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public void MalformedInputIsRefusedWithoutThrowing(string? code) =>
        Assert.False(Totp.Verify(Seed(20), code, 1111111111L));

    [Fact]
    public void SpacesAsTypedByAPhoneAreAccepted()
    {
        var secret = Seed(20);
        const long now = 1234567890L;
        var current = Totp.Compute(secret, now);

        // As aplicações mostram "123 456"; recusar o espaço seria castigar quem copia.
        Assert.True(Totp.Verify(secret, current[..3] + " " + current[3..], now));
    }

    [Fact]
    public void TheDefaultShapeIsWhatAuthenticatorApplicationsAssume()
    {
        var shape = TotpParameters.Default;

        Assert.Equal(TotpAlgorithm.Sha1, shape.Algorithm);
        Assert.Equal(6, shape.Digits);
        Assert.Equal(30, shape.PeriodSeconds);
        Assert.Equal(6, Totp.Compute(Seed(20), 1111111111L).Length);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(0)]
    [InlineData(9)]
    public void AnUnsupportedDigitCountIsRefused(int digits) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TotpParameters(Digits: digits).Validate());

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    [InlineData(301)]
    public void AnUnsupportedPeriodIsRefused(int period) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new TotpParameters(PeriodSeconds: period).Validate());

    [Fact]
    public void AnEmptySecretIsRefusedRatherThanProducingACode() =>
        Assert.Throws<ArgumentException>(() => Totp.Compute([], 1111111111L));
}
