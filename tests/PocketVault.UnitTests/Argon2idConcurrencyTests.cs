// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.UnitTests;

[CollectionDefinition("Argon2id resource budget", DisableParallelization = true)]
public sealed class Argon2idResourceBudgetCollection { }

[Collection("Argon2id resource budget")]
public sealed class Argon2idConcurrencyTests
{
    [Fact]
    public async Task DerivationsShareOneMemorySlotAndReleaseItAfterFailure()
    {
        using var firstEntered = new ManualResetEventSlim();
        using var releaseFirst = new ManualResetEventSlim();
        using var secondEntered = new ManualResetEventSlim();
        var calls = 0;
        var service = new Argon2idKeyDerivationService(
            static () => { },
            () =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    firstEntered.Set();
                    releaseFirst.Wait(TimeSpan.FromSeconds(5));
                }
                else secondEntered.Set();
                throw new InvalidOperationException("synthetic test stop");
            });

        var first = Task.Run(() => Assert.Throws<InvalidOperationException>(() => Derive(service)));
        Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(5)));
        var second = Task.Run(() => Assert.Throws<InvalidOperationException>(() => Derive(service)));
        Assert.False(secondEntered.Wait(TimeSpan.FromMilliseconds(200)));

        releaseFirst.Set();
        await Task.WhenAll(first, second);
        Assert.True(secondEntered.IsSet);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task DerivationQueueRejectsExcessWaitersWithoutStartingMoreKdfWork()
    {
        using var firstEntered = new ManualResetEventSlim();
        using var releaseFirst = new ManualResetEventSlim();
        var service = new Argon2idKeyDerivationService(
            static () => { },
            () =>
            {
                firstEntered.Set();
                releaseFirst.Wait(TimeSpan.FromSeconds(5));
                throw new InvalidOperationException("synthetic test stop");
            });

        var first = Task.Run(() => Assert.Throws<InvalidOperationException>(() => Derive(service)));
        Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(5)));
        var waiters = new[]
        {
            Task.Run(() => Assert.Throws<InvalidOperationException>(() => Derive(service))),
            Task.Run(() => Assert.Throws<InvalidOperationException>(() => Derive(service)))
        };
        Assert.True(SpinWait.SpinUntil(() => Argon2idKeyDerivationService.QueuedDerivations == 2, TimeSpan.FromSeconds(5)));

        var rejected = Task.Run(() => Assert.Throws<InvalidOperationException>(() => Derive(service)));
        try { await rejected.WaitAsync(TimeSpan.FromSeconds(2)); }
        finally { releaseFirst.Set(); }
        await Task.WhenAll(first, Task.WhenAll(waiters), rejected);
        Assert.Equal(0, Argon2idKeyDerivationService.QueuedDerivations);
    }

    private static byte[] Derive(Argon2idKeyDerivationService service) =>
        service.DeriveKey("synthetic-password"u8, new byte[16], new KdfParameters(64 * 1024, 1, 1), 32);
}
