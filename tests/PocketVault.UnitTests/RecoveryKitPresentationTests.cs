// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.UnitTests;

public sealed class RecoveryKitPresentationTests
{
    [Fact]
    public async Task RecoverySetupIsOnlyAvailableDuringAnUnlockedSession()
    {
        await using var fixture = new PresentationFixture();

        Assert.False(fixture.Shell.RecoveryKit.PrepareCommand.CanExecute(null));
        await fixture.UnlockAsync();
        fixture.Shell.RecoveryKit.Password = "synthetic-only";
        Assert.True(fixture.Shell.RecoveryKit.PrepareCommand.CanExecute(null));

        await fixture.Shell.LockAsync();
        Assert.False(fixture.Shell.RecoveryKit.PrepareCommand.CanExecute(null));
        Assert.Empty(fixture.Shell.RecoveryKit.RecoveryCode);
    }

    [Fact]
    public async Task LockedRecoveryEntryDoesNotCreateANormalVaultSession()
    {
        await using var fixture = new PresentationFixture();

        fixture.Shell.StartVaultRecovery();

        Assert.True(fixture.Shell.IsVaultRecoveryMode);
        Assert.False(fixture.Shell.ShowUnlockForm);
        Assert.False(fixture.Shell.IsUnlocked);

        fixture.Shell.CancelVaultRecovery();
        Assert.False(fixture.Shell.IsVaultRecoveryMode);
        Assert.True(fixture.Shell.ShowUnlockForm);
    }
}
