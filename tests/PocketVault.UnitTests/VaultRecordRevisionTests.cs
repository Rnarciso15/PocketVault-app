// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// A revisão é a mesma definição no cofre local e na store cifrada do Web. Estes testes fixam-na
/// porque duas cópias que divergissem tornariam uma revisão legítima de um lado inválida do outro.
/// </summary>
public sealed class VaultRecordRevisionTests
{
    [Fact]
    public void TheRangeIsOneToTwoToThePowerOfSixtyTwo()
    {
        Assert.Equal(1, VaultRecordRevision.Minimum);
        Assert.Equal(4_611_686_018_427_387_904, VaultRecordRevision.Maximum);

        Assert.True(VaultRecordRevision.IsValid(VaultRecordRevision.Minimum));
        Assert.True(VaultRecordRevision.IsValid(VaultRecordRevision.Maximum));
        Assert.False(VaultRecordRevision.IsValid(0));
        Assert.False(VaultRecordRevision.IsValid(-1));
        Assert.False(VaultRecordRevision.IsValid(VaultRecordRevision.Maximum + 1));
        Assert.False(VaultRecordRevision.IsValid(long.MaxValue));
    }

    /// <summary>
    /// O topo do intervalo não cabe num inteiro seguro de JavaScript, e é por isso que a revisão
    /// viaja como texto. Se este teste falhar, o transporte numérico voltou a ser possível de
    /// acreditar — e não é.
    /// </summary>
    [Fact]
    public void TheRangeExceedsWhatAJavaScriptNumberHoldsExactly()
    {
        const long javaScriptSafeInteger = (1L << 53) - 1;

        Assert.True(VaultRecordRevision.Maximum > javaScriptSafeInteger);
        Assert.Equal("4611686018427387904", VaultRecordRevision.ToCanonicalString(VaultRecordRevision.Maximum));
    }

    [Fact]
    public void EveryGeneratedRevisionIsInsideTheRange()
    {
        for (var attempt = 0; attempt < 5_000; attempt++)
        {
            Assert.True(VaultRecordRevision.IsValid(VaultRecordRevision.Next()));
        }
    }

    /// <summary>
    /// Aleatória, não um contador. Um contador diria a quem obtivesse o cofre, ou a quem alojasse
    /// a store, quantas vezes cada password foi alterada (ADR-0014).
    /// </summary>
    [Fact]
    public void GeneratedRevisionsAreRandomRatherThanSequential()
    {
        var drawn = new HashSet<long>();
        for (var attempt = 0; attempt < 2_000; attempt++)
        {
            drawn.Add(VaultRecordRevision.Next());
        }

        Assert.Equal(2_000, drawn.Count);
        Assert.True(drawn.Count(value => value < 1_000_000) <= 1,
            "2000 draws landing in the low range would mean the generator is not spread over 62 bits");
    }

    [Fact]
    public void ANewRevisionIsNeverTheOneItReplaces()
    {
        for (var attempt = 0; attempt < 1_000; attempt++)
        {
            var previous = VaultRecordRevision.Next();
            Assert.NotEqual(previous, VaultRecordRevision.Next(previous));
        }
    }

    [Theory]
    [InlineData("1", 1L)]
    [InlineData("7", 7L)]
    [InlineData("4611686018427387904", 4_611_686_018_427_387_904L)]
    public void CanonicalDecimalTextRoundTrips(string text, long expected)
    {
        Assert.True(VaultRecordRevision.TryParse(text, out var revision));
        Assert.Equal(expected, revision);
        Assert.Equal(text, VaultRecordRevision.ToCanonicalString(revision));
    }

    /// <summary>Uma revisão tem exatamente uma representação; tudo o resto falha fechado.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("1.0")]
    [InlineData("0x1")]
    [InlineData("1e3")]
    [InlineData("١")]
    [InlineData("4611686018427387905")]
    [InlineData("9223372036854775807")]
    [InlineData("99999999999999999999")]
    public void NonCanonicalOrOutOfRangeTextIsRejected(string? text)
    {
        Assert.False(VaultRecordRevision.TryParse(text, out var revision));
        Assert.Equal(0, revision);
    }
}
