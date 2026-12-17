// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Bundles;

namespace PocketVault.WebBackup.Tests.Bundles;

public sealed class BundlePathPolicyTests
{
    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("/rooted.txt")]
    [InlineData("C:/drive.txt")]
    [InlineData("a/../../outside.txt")]
    [InlineData("a\\..\\outside.txt")]
    [InlineData("a//b.txt")]
    [InlineData("a/./b.txt")]
    [InlineData("a/")]
    [InlineData("CON.txt")]
    [InlineData("documents/NUL/file.pvchunk")]
    [InlineData("documents/trailing./file.pvchunk")]
    public void Rejects_unsafe_paths(string path)
    {
        Assert.Throws<InvalidDataException>(() => BundlePathPolicy.Validate(path));
    }

    [Theory]
    [InlineData("database/pocketvault.bak")]
    [InlineData("documents/ab/cd.pvchunk")]
    public void Accepts_relative_posix_paths(string path)
    {
        Assert.Equal(path, BundlePathPolicy.Validate(path));
    }
}
