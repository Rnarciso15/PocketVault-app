// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Infrastructure.Lifecycle;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Uma aplicação por cofre. Testado com objetos de kernel reais, não simulados: é o próprio
/// mecanismo do sistema operativo que se quer provar.
/// </summary>
public sealed class SingleInstanceGuardTests
{
    private static string Scope(string name) => Path.Combine(Path.GetTempPath(), "PocketVaultTests", name, "vault.db");

    [Fact]
    public void TheSecondGuardOverTheSameVaultIsNotTheFirst()
    {
        var path = Scope(Guid.NewGuid().ToString("N"));
        using var first = SingleInstanceGuard.Acquire(path);
        using var second = SingleInstanceGuard.Acquire(path);

        Assert.True(first.IsFirst);
        Assert.False(second.IsFirst);
    }

    [Fact]
    public void TwoDifferentVaultsBothOpen()
    {
        // Duas pens são dois cofres, e devem poder estar abertas ao mesmo tempo. Um bloqueio
        // por aplicação, em vez de por cofre, castigaria quem tem mais do que uma.
        using var one = SingleInstanceGuard.Acquire(Scope(Guid.NewGuid().ToString("N")));
        using var other = SingleInstanceGuard.Acquire(Scope(Guid.NewGuid().ToString("N")));

        Assert.True(one.IsFirst);
        Assert.True(other.IsFirst);
    }

    [Fact]
    public void ReleasingTheFirstLetsTheNextOneIn()
    {
        var path = Scope(Guid.NewGuid().ToString("N"));
        var first = SingleInstanceGuard.Acquire(path);
        Assert.True(first.IsFirst);
        first.Dispose();

        using var next = SingleInstanceGuard.Acquire(path);

        // Sem isto, fechar a aplicação deixava o cofre inacessível até reiniciar a sessão.
        Assert.True(next.IsFirst);
    }

    [Fact]
    public void TheSecondInstanceWakesTheFirstInsteadOfOpening()
    {
        var path = Scope(Guid.NewGuid().ToString("N"));
        using var first = SingleInstanceGuard.Acquire(path);
        using var woken = new ManualResetEventSlim(false);
        first.ListenForOtherInstances(() => woken.Set());

        using (var second = SingleInstanceGuard.Acquire(path))
        {
            Assert.False(second.IsFirst);
            second.SignalExisting();
        }

        Assert.True(woken.Wait(TimeSpan.FromSeconds(5)), "A primeira instância não foi acordada.");
    }

    [Fact]
    public void ThePathIsNormalisedSoTheSameVaultIsTheSameVault()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVaultTests", Guid.NewGuid().ToString("N"));
        using var first = SingleInstanceGuard.Acquire(Path.Combine(directory, "vault.db"));
        using var second = SingleInstanceGuard.Acquire(Path.Combine(directory, "sub", "..", "VAULT.DB"));

        Assert.True(first.IsFirst);
        Assert.False(second.IsFirst);
    }
}
