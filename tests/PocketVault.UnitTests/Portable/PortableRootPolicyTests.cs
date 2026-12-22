// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
#if POCKETVAULT_PORTABLE
using PocketVault.Core.Persistence;
using Xunit;

namespace PocketVault.UnitTests.Portable;

public sealed class PortableRootPolicyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pvport-ut-" + Guid.NewGuid().ToString("N"));
    public PortableRootPolicyTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Marker() => File.WriteAllText(Path.Combine(_dir, PortableRootPolicy.MarkerFileName), "x");
    private static Func<string, string?> Ntfs => _ => "NTFS";
    private static Func<string, bool> NoReparse => _ => false;

    [Fact]
    public void Resolves_data_folder_next_to_executable_when_marker_present()
    {
        Marker();
        Assert.Equal(Path.Combine(_dir, "PocketVaultData"), PortableRootPolicy.Resolve(_dir, false, Ntfs, NoReparse));
    }

    [Fact]
    public void Refuses_without_marker()
    {
        var e = Assert.Throws<PortableRootException>(() => PortableRootPolicy.Resolve(_dir, false, Ntfs, NoReparse));
        Assert.Equal(PortableRootFailure.MarkerMissing, e.Reason);
    }

    [Fact]
    public void Refuses_when_packaged_even_with_marker()
    {
        Marker();
        Assert.Equal(PortableRootFailure.PackagedIdentity,
            Assert.Throws<PortableRootException>(() => PortableRootPolicy.Resolve(_dir, true, Ntfs, NoReparse)).Reason);
    }

    [Theory]
    [InlineData("NTFS")]
    [InlineData("exFAT")]
    public void Accepts_ntfs_and_exfat(string fs)
    {
        Marker();
        Assert.Equal(Path.Combine(_dir, "PocketVaultData"), PortableRootPolicy.Resolve(_dir, false, _ => fs, NoReparse));
    }

    [Theory]
    [InlineData("FAT32")]
    [InlineData("ReFS")]
    [InlineData(null)]
    public void Refuses_everything_but_ntfs_and_exfat(string? fs)
    {
        Marker();
        Assert.Equal(PortableRootFailure.UnsupportedFileSystem,
            Assert.Throws<PortableRootException>(() => PortableRootPolicy.Resolve(_dir, false, _ => fs, NoReparse)).Reason);
    }

    [Fact]
    public void Refuses_reparse_points_and_unc_and_relative_paths()
    {
        Marker();
        Assert.Equal(PortableRootFailure.ReparsePoint,
            Assert.Throws<PortableRootException>(() => PortableRootPolicy.Resolve(_dir, false, Ntfs, p => p == _dir)).Reason);
        Assert.Equal(PortableRootFailure.NotLocalPath,
            Assert.Throws<PortableRootException>(() => PortableRootPolicy.Resolve(@"\servidor\partilha\pv", false, Ntfs, NoReparse)).Reason);
        Assert.Equal(PortableRootFailure.NotLocalPath,
            Assert.Throws<PortableRootException>(() => PortableRootPolicy.Resolve(@"pv", false, Ntfs, NoReparse)).Reason);
    }

    [Fact]
    public void Missing_database_after_sentinel_is_unavailable_never_first_run()
    {
        var root = Path.Combine(_dir, "PocketVaultData");
        PortableRootPolicy.EnsureWritable(root);
        Assert.Equal(PortableVaultState.FirstRun, PortableRootPolicy.Inspect(root));
        PortableRootPolicy.WriteSentinel(root);
        Assert.Equal(PortableVaultState.Unavailable, PortableRootPolicy.Inspect(root));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        File.WriteAllBytes(Path.Combine(root, "data", "vault.db"), [1]);
        Assert.Equal(PortableVaultState.Ready, PortableRootPolicy.Inspect(root));
    }
}
#endif
