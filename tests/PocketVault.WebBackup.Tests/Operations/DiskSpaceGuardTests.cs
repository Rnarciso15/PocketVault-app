// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup.Tests.Operations;

public sealed class DiskSpaceGuardTests
{
    [Fact]
    public void Required_space_includes_reserve_and_fails_before_writing_when_insufficient()
    {
        Assert.Equal(150, DiskSpaceGuard.GetRequiredBytes(100, 50));
        Assert.Throws<InsufficientDiskSpaceException>(() => DiskSpaceGuard.ValidateAvailable(150, 149));
        DiskSpaceGuard.ValidateAvailable(150, 150);
    }

    [Fact]
    public void Invalid_space_values_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskSpaceGuard.GetRequiredBytes(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskSpaceGuard.ValidateAvailable(1, -1));
    }
}
