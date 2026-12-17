// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Recovery;

namespace PocketVault.UnitTests;

public sealed class RecoveryKitKeyCodecTests
{
    [Fact]
    public void FormatAndParseRoundTripA256BitKeyWithDistinctPrefix()
    {
        var key = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        var parsed = new byte[32];
        try
        {
            var formatted = RecoveryKitKeyCodec.Format(key);
            Assert.StartsWith("PVKR1-", formatted);
            Assert.Equal(13, formatted.Count(character => character == '-'));
            Assert.True(RecoveryKitKeyCodec.TryParse(formatted.AsSpan(), parsed));
            Assert.Equal(key, parsed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(parsed);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("PVKR2-AAAA")]
    [InlineData("PVKR1-AAAA")]
    [InlineData("PVKR1-0000-0000-0000-0000-0000-0000-0000-0000-0000-0000-0000-0000-0000")]
    [InlineData("PVKR1-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void RejectsWrongPrefixAlphabetAndLength(string value)
    {
        var destination = Enumerable.Repeat((byte)0x5A, 32).ToArray();
        try
        {
            Assert.False(RecoveryKitKeyCodec.TryParse(value.AsSpan(), destination));
            Assert.All(destination, item => Assert.Equal((byte)0, item));
        }
        finally { CryptographicOperations.ZeroMemory(destination); }
    }

    [Fact]
    public void AcceptsAsciiCaseAndWhitespaceBetweenGroups()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var parsed = new byte[32];
        try
        {
            var formatted = RecoveryKitKeyCodec.Format(key);
            var spaced = formatted.ToLowerInvariant().Replace('-', ' ');
            Assert.True(RecoveryKitKeyCodec.TryParse(spaced.AsSpan(), parsed));
            Assert.Equal(key, parsed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(parsed);
        }
    }

    [Fact]
    public void RejectsNonCanonicalFinalBase32BitsAndUnicodeLookalikes()
    {
        var key = new byte[32];
        var formatted = RecoveryKitKeyCodec.Format(key);
        var parsed = new byte[32];
        try
        {
            var nonCanonical = string.Concat(formatted.AsSpan(0, formatted.Length - 1), "B");
            Assert.False(RecoveryKitKeyCodec.TryParse(nonCanonical.AsSpan(), parsed));
            Assert.All(parsed, item => Assert.Equal((byte)0, item));
            var lookalike = formatted.Replace('P', '\u03A1');
            Assert.False(RecoveryKitKeyCodec.TryParse(lookalike.AsSpan(), parsed));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(parsed);
        }
    }

    [Fact]
    public void RejectsOversizedInputBeforeDecoding()
    {
        var destination = Enumerable.Repeat((byte)0x5A, 32).ToArray();
        try
        {
            Assert.False(RecoveryKitKeyCodec.TryParse(new string(' ', 257).AsSpan(), destination));
            Assert.All(destination, item => Assert.Equal((byte)0, item));
        }
        finally { CryptographicOperations.ZeroMemory(destination); }
    }
}
