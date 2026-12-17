// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

public sealed class VaultAccessCommitBarrierTests
{
    private static (VaultAccess Access, byte[] Key) CreateAccess()
    {
        var key = Enumerable.Repeat((byte)7, 32).ToArray();
        return (new VaultAccess(new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id,
            new KdfParameters(65536, 3, 1), new byte[16], Guid.NewGuid(), [1]), new SensitiveBuffer(key)), key);
    }

    [Fact]
    public async Task RevocationBeforeCommitPreventsTheWriteCallback()
    {
        var (access, _) = CreateAccess();
        using (access)
        {
        access.Revoke();
        var invoked = false;

        await Assert.ThrowsAsync<VaultLockedException>(() => access.CommitAsync(() =>
        {
            invoked = true;
            return Task.FromResult(true);
        }));

        Assert.False(invoked);
        }
    }

    [Fact]
    public async Task CommitThatLinearizesFirstCanFinishWhileRevocationStillClearsTheKey()
    {
        var (access, key) = CreateAccess();
        using (access)
        {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commit = access.CommitAsync(async () =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        });

        await entered.Task;
        access.Revoke();
        Assert.True(access.IsRevoked);
        Assert.All(key, value => Assert.Equal((byte)0, value));
        release.SetResult();

        Assert.True(await commit);
        Assert.Throws<VaultLockedException>(() => access.ThrowIfRevoked());
        }
    }
}
