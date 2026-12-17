// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using System.Security.Cryptography;

namespace PocketVault.UnitTests;

public sealed class PasswordGeneratorTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(256)]
    public void GeneratorAcceptsConfiguredBoundaryLengths(int length)
    {
        var password = PasswordGenerator.Generate(new PasswordGeneratorOptions(length, Symbols: false));
        try { Assert.Equal(length, password.Length); }
        finally { CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(password.AsSpan())); }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(257)]
    public void GeneratorRejectsOutOfRangeLengths(int length) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PasswordGenerator.Generate(new PasswordGeneratorOptions(length)));

    [Fact]
    public void GeneratorRequiresAtLeastOneCharacterGroup() =>
        Assert.Throws<ArgumentException>(() => PasswordGenerator.Generate(new PasswordGeneratorOptions(20, false, false, false, false)));

    [Fact]
    public void GeneratorHonorsLengthAndRequiredSets()
    {
        var password = PasswordGenerator.Generate(new PasswordGeneratorOptions(40));
        try
        {
            Assert.Equal(40, password.Length);
            Assert.Contains(password, char.IsUpper);
            Assert.Contains(password, char.IsLower);
            Assert.Contains(password, char.IsDigit);
            Assert.Contains(password, c => !char.IsLetterOrDigit(c));
        }
        finally { CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(password.AsSpan())); }
    }

    [Fact]
    public void AmbiguousCharactersCanBeExcluded()
    {
        for (var i = 0; i < 100; i++)
        {
            var password = PasswordGenerator.Generate(new PasswordGeneratorOptions(64, Symbols: false, ExcludeAmbiguous: true));
            try { Assert.DoesNotContain(password, c => "Il1O0o".Contains(c)); }
            finally { CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(password.AsSpan())); }
        }
    }

    [Fact]
    public void EveryCombinationOfGroupsIncludesEachChosenTypeOrIsRejected()
    {
        for (var mask = 0; mask < 16; mask++)
        {
            var options = new PasswordGeneratorOptions(4, (mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0);
            if (mask == 0) { Assert.Throws<ArgumentException>(() => PasswordGenerator.Generate(options)); continue; }
            var password = PasswordGenerator.Generate(options);
            try
            {
                Assert.Equal(options.Uppercase, password.Any(char.IsUpper));
                Assert.Equal(options.Lowercase, password.Any(char.IsLower));
                Assert.Equal(options.Digits, password.Any(char.IsDigit));
                Assert.Equal(options.Symbols, password.Any(c => !char.IsLetterOrDigit(c)));
            }
            finally { CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(password.AsSpan())); }
        }
    }

    /// <summary>Web e Desktop partilham a receita: os alfabetos, o conjunto ambíguo e os limites têm de ser idênticos.</summary>
    [Fact]
    public void WebGeneratorMirrorsDesktopAlphabetsAndBounds()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PocketVault.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var js = File.ReadAllText(Path.Combine(dir!.FullName, "src", "PocketVault.BrowserCore", "src", "password-generator", "password-generator.js"));
        var cs = File.ReadAllText(Path.Combine(dir.FullName, "src", "PocketVault.Core", "Cryptography", "PasswordGenerator.cs"));
        foreach (var literal in new[] { "ABCDEFGHIJKLMNOPQRSTUVWXYZ", "abcdefghijklmnopqrstuvwxyz", "0123456789", "!@#$%^&*()-_=+[]{}:,.?", "Il1O0o" })
        {
            Assert.Contains($"\"{literal}\"", js);
            Assert.Contains($"\"{literal}\"", cs);
        }
        Assert.Contains("MIN_LENGTH = 4", js);
        Assert.Contains("MAX_LENGTH = 256", js);
        Assert.Contains("is < 4 or > 256", cs);
    }
}
