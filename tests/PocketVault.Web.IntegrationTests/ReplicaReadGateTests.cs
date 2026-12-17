// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using PocketVault.Web.EncryptedReplica;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Limite de leituras simultâneas da réplica (revisão .NET de 2026-11-18, I4): configuração e semântica do semáforo.</summary>
public sealed class ReplicaReadGateTests
{
    private static IConfiguration Configure(string? value) => new ConfigurationBuilder()
        .AddInMemoryCollection(value is null ? [] : new Dictionary<string, string?> { [ReplicaReadGate.SettingName] = value }).Build();

    [Fact]
    public void The_default_is_two_concurrent_reads_and_the_setting_overrides_it()
    {
        Assert.Equal(2, ReplicaReadGate.FromConfiguration(Configure(null)).MaximumConcurrentReads);
        Assert.Equal(1, ReplicaReadGate.FromConfiguration(Configure("1")).MaximumConcurrentReads);
        Assert.Equal(16, ReplicaReadGate.FromConfiguration(Configure("16")).MaximumConcurrentReads);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("17")]
    [InlineData("many")]
    [InlineData("")]
    [InlineData("2.5")]
    public void An_invalid_setting_stops_the_start_up_without_echoing_the_value(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => ReplicaReadGate.FromConfiguration(Configure(value)));
        Assert.Contains(ReplicaReadGate.SettingName, error.Message, StringComparison.Ordinal);
        if (value.Length > 0) Assert.DoesNotContain(value, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Entering_never_waits_and_exiting_frees_exactly_one_slot()
    {
        var gate = new ReplicaReadGate(2);
        Assert.True(gate.TryEnter());
        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());
        gate.Exit();
        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReplicaReadGate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReplicaReadGate(17));
    }
}
