// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using PocketVault.Web.Auth;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Limite de verificações de password simultâneas (rajada de logins, 2026-12-16): configuração, fila e recusa.</summary>
public sealed class PasswordVerificationGateTests
{
    private static IConfiguration Configure(string? value) => new ConfigurationBuilder()
        .AddInMemoryCollection(value is null ? [] : new Dictionary<string, string?> { [PasswordVerificationGate.SettingName] = value }).Build();

    [Fact]
    public void The_default_follows_the_processor_count_and_the_setting_overrides_it()
    {
        Assert.Equal(Math.Clamp(Environment.ProcessorCount, 1, 16), PasswordVerificationGate.FromConfiguration(Configure(null)).MaximumConcurrent);
        Assert.Equal(3, PasswordVerificationGate.FromConfiguration(Configure("3")).MaximumConcurrent);
        Assert.Equal(64, PasswordVerificationGate.FromConfiguration(Configure("64")).MaximumConcurrent);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65")]
    [InlineData("-1")]
    [InlineData("many")]
    [InlineData("")]
    [InlineData("2.5")]
    public void An_invalid_setting_stops_the_start_up_without_echoing_the_value(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => PasswordVerificationGate.FromConfiguration(Configure(value)));
        Assert.Contains(PasswordVerificationGate.SettingName, error.Message, StringComparison.Ordinal);
        if (value.Length > 0) Assert.DoesNotContain(value, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_free_slot_is_taken_at_once_and_exiting_frees_exactly_one()
    {
        var gate = new PasswordVerificationGate(2, TimeSpan.FromMilliseconds(30));
        Assert.True(await gate.TryEnterAsync(CancellationToken.None));
        Assert.True(await gate.TryEnterAsync(CancellationToken.None));
        Assert.False(await gate.TryEnterAsync(CancellationToken.None));   // cheio: espera 30 ms e desiste
        gate.Exit();
        Assert.True(await gate.TryEnterAsync(CancellationToken.None));
        Assert.False(await gate.TryEnterAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_short_queue_hands_the_slot_to_a_waiter_before_the_timeout()
    {
        var gate = new PasswordVerificationGate(1, TimeSpan.FromSeconds(5));
        Assert.True(await gate.TryEnterAsync(CancellationToken.None));
        var waiter = gate.TryEnterAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.False(waiter.IsCompleted);
        gate.Exit();
        Assert.True(await waiter.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Beyond_the_queue_capacity_the_request_is_refused_without_waiting()
    {
        var gate = new PasswordVerificationGate(1, TimeSpan.FromSeconds(30));   // fila máxima = 8
        Assert.True(await gate.TryEnterAsync(CancellationToken.None));
        using var cancel = new CancellationTokenSource();
        var queued = Enumerable.Range(0, gate.MaximumQueued).Select(_ => gate.TryEnterAsync(cancel.Token)).ToArray();
        await Task.Delay(50);
        var started = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(await gate.TryEnterAsync(CancellationToken.None));
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2), "O excedente da fila tem de ser recusado de imediato.");
        cancel.Cancel();
        foreach (var task in queued) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        gate.Exit();
        Assert.True(await gate.TryEnterAsync(CancellationToken.None));   // as esperas canceladas não perderam vagas
    }
}
