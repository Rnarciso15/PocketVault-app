// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;
using Xunit;

namespace PocketVault.UnitTests;

public sealed class ClientCapabilityTests
{
    [Fact]
    public void NoHeaderMeansCapabilityZero()
    {
        foreach (IReadOnlyList<string?>? none in new IReadOnlyList<string?>?[] { null, [] })
        {
            var reading = ClientCapability.Read(none);
            Assert.Equal(ClientCapabilityDeclaration.Absent, reading.Declaration);
            Assert.Equal(0, reading.Effective);
            Assert.Equal("absent", reading.Label);
        }
    }

    [Theory]
    [InlineData("0", 0, "0")]
    [InlineData("1", 1, "1")]
    [InlineData("2", 2, "newer")]
    [InlineData("255", 255, "newer")]
    [InlineData("999", 999, "newer")]
    public void ACanonicalNumberIsAcceptedAsDeclared(string text, int value, string label)
    {
        var reading = ClientCapability.Read([text]);
        Assert.Equal(ClientCapabilityDeclaration.Valid, reading.Declaration);
        Assert.Equal(value, reading.Declared);
        Assert.Equal(value, reading.Effective);
        Assert.Equal(label, reading.Label);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("01")]
    [InlineData("00")]
    [InlineData("1.0")]
    [InlineData("1e0")]
    [InlineData("0x1")]
    [InlineData("one")]
    [InlineData("١")] // dígito árabe-índico: só ASCII
    [InlineData("1000")]
    [InlineData("1\n")]
    public void AnythingNotACanonicalNumberIsInvalidAndEffectivelyZero(string text)
    {
        var reading = ClientCapability.Read([text]);
        Assert.Equal(ClientCapabilityDeclaration.Invalid, reading.Declaration);
        Assert.Equal(0, reading.Effective);
        Assert.Equal("invalid", reading.Label);
    }

    [Fact]
    public void ANullValueIsInvalid() => Assert.Equal(ClientCapabilityDeclaration.Invalid, ClientCapability.Read([null]).Declaration);

    [Theory]
    [InlineData("1,1")]
    [InlineData("1, 2")]
    [InlineData(",")]
    public void CommaSeparatedValuesAreRepeated(string text) =>
        Assert.Equal(ClientCapabilityDeclaration.Repeated, ClientCapability.Read([text]).Declaration);

    [Fact]
    public void MoreThanOneHeaderIsRepeatedEvenWhenTheValuesAgree()
    {
        var reading = ClientCapability.Read(["1", "1"]);
        Assert.Equal(ClientCapabilityDeclaration.Repeated, reading.Declaration);
        Assert.Equal(0, reading.Effective);
    }

    [Fact]
    public void AnExcessiveValueIsNeverEchoedAndNeverTrusted()
    {
        var reading = ClientCapability.Read([new string('9', 4096)]);
        Assert.Equal(ClientCapabilityDeclaration.Excessive, reading.Declaration);
        Assert.Equal(0, reading.Effective);
        Assert.Equal("excessive", reading.Label);
    }

    [Fact]
    public void ThisBinaryDeclaresThePhaseZeroCapability()
    {
        Assert.Equal("X-PV-Client-Capability", ClientCapability.HeaderName);
        Assert.Equal("1", ClientCapability.CurrentHeaderValue);
        Assert.Equal(ClientCapability.CurrentHeaderValue, ClientCapability.Read([ClientCapability.CurrentHeaderValue]).Declared.ToString());
    }
}
