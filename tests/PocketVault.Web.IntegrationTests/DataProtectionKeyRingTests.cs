// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Hosting;
using System.Security.Principal;

namespace PocketVault.Web.IntegrationTests;

public sealed class DataProtectionKeyRingTests
{
    private const string ContentRoot = @"C:\PocketVaultTest\wwwroot";

    [Fact]
    public void Production_requires_a_persistent_key_ring_path()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            DataProtectionKeyRing.ResolvePath(null, true, ContentRoot, ContentRoot));

        Assert.Equal("PocketVault Web requires persistent Data Protection keys in Production.", error.Message);
    }

    [Fact]
    public void Production_resolves_the_private_folder_relative_to_the_content_root()
    {
        var path = DataProtectionKeyRing.ResolvePath("../private/keys", true, ContentRoot, ContentRoot);

        Assert.Equal(@"C:\PocketVaultTest\private\keys", path);
    }

    [Fact]
    public void Production_rejects_a_key_ring_inside_the_public_root()
    {
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionKeyRing.ResolvePath("keys", true, ContentRoot, ContentRoot));
    }

    [Fact]
    public void Production_rejects_a_path_that_normalizes_back_into_the_public_root()
    {
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionKeyRing.ResolvePath("../wwwroot/keys", true, ContentRoot, ContentRoot));
    }

    [Theory]
    [InlineData(@"\\?\C:\PocketVaultTest\wwwroot\keys")]
    [InlineData(@"\\.\C:\PocketVaultTest\wwwroot\keys")]
    public void Production_rejects_windows_namespace_paths_that_alias_the_public_root(string path)
    {
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionKeyRing.ResolvePath(path, true, ContentRoot, ContentRoot));
    }

    [Fact]
    public void Production_rejects_a_key_ring_reached_through_a_junction_to_the_public_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultDataProtectionTests", Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(root, "wwwroot");
        var privateJunction = Path.Combine(root, "private");
        Directory.CreateDirectory(webRoot);
        try
        {
            using var process = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add("/c");
            process.StartInfo.ArgumentList.Add("mklink");
            process.StartInfo.ArgumentList.Add("/J");
            process.StartInfo.ArgumentList.Add(privateJunction);
            process.StartInfo.ArgumentList.Add(webRoot);
            Assert.True(process.Start());
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, "Could not create a temporary junction for the path safety test.");

            Assert.Throws<InvalidOperationException>(() =>
                DataProtectionKeyRing.ResolvePath("../private/keys", true, webRoot, webRoot));
        }
        finally
        {
            if (Directory.Exists(privateJunction)
                && (File.GetAttributes(privateJunction) & FileAttributes.ReparsePoint) != 0)
                Directory.Delete(privateJunction, false);
            var fullRoot = Path.GetFullPath(root);
            var tempBase = Path.GetFullPath(Path.GetTempPath());
            if (fullRoot.StartsWith(tempBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, true);
        }
    }

    [Fact]
    public void Production_rejects_a_key_ring_reached_through_a_dangling_junction_into_the_public_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultDataProtectionTests", Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(root, "wwwroot");
        var privateJunction = Path.Combine(root, "private");
        Directory.CreateDirectory(webRoot);
        try
        {
            using var process = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add("/c");
            process.StartInfo.ArgumentList.Add("mklink");
            process.StartInfo.ArgumentList.Add("/J");
            process.StartInfo.ArgumentList.Add(privateJunction);
            process.StartInfo.ArgumentList.Add(Path.Combine(webRoot, "future"));
            Assert.True(process.Start());
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, "Could not create a dangling temporary junction for the path safety test.");

            Assert.Throws<InvalidOperationException>(() =>
                DataProtectionKeyRing.ResolvePath("../private/keys", true, webRoot, webRoot));
        }
        finally
        {
            if (Directory.Exists(privateJunction)
                && (File.GetAttributes(privateJunction) & FileAttributes.ReparsePoint) != 0)
                Directory.Delete(privateJunction, false);
            var fullRoot = Path.GetFullPath(root);
            var tempBase = Path.GetFullPath(Path.GetTempPath());
            if (fullRoot.StartsWith(tempBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, true);
        }
    }

    [Fact]
    public void Production_rejects_a_key_ring_replaced_with_a_public_junction_after_initial_resolution()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultDataProtectionTests", Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(root, "wwwroot");
        var privateRoot = Path.Combine(root, "private");
        var keyRing = Path.Combine(privateRoot, "keys");
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(privateRoot);
        try
        {
            var resolvedPath = DataProtectionKeyRing.ResolvePath("../private/keys", true, webRoot, webRoot);
            using var process = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add("/c");
            process.StartInfo.ArgumentList.Add("mklink");
            process.StartInfo.ArgumentList.Add("/J");
            process.StartInfo.ArgumentList.Add(keyRing);
            process.StartInfo.ArgumentList.Add(webRoot);
            Assert.True(process.Start());
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, "Could not create a temporary junction for the path replacement test.");

            Assert.Throws<InvalidOperationException>(() => DataProtectionKeyRing.EnsurePersistentDirectory(resolvedPath!, webRoot));
            Assert.Empty(Directory.EnumerateFileSystemEntries(webRoot));
        }
        finally
        {
            if (Directory.Exists(keyRing) && (File.GetAttributes(keyRing) & FileAttributes.ReparsePoint) != 0)
                Directory.Delete(keyRing, false);
            var fullRoot = Path.GetFullPath(root);
            var tempBase = Path.GetFullPath(Path.GetTempPath());
            if (fullRoot.StartsWith(tempBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, true);
        }
    }

    [Fact]
    public void Production_rejects_a_trailing_dot_alias_of_the_public_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultDataProtectionTests", Guid.NewGuid().ToString("N"));
        var webRoot = Path.Combine(root, "wwwroot");
        Directory.CreateDirectory(webRoot);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                DataProtectionKeyRing.ResolvePath("../wwwroot./keys", true, webRoot, webRoot));
        }
        finally
        {
            var fullRoot = Path.GetFullPath(root);
            var tempBase = Path.GetFullPath(Path.GetTempPath());
            if (fullRoot.StartsWith(tempBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, true);
        }
    }

    [Fact]
    public void Non_production_keeps_the_platform_default_when_no_path_is_configured()
    {
        Assert.Null(DataProtectionKeyRing.ResolvePath(null, false, ContentRoot, ContentRoot));
    }

    [Fact]
    public void Production_creates_a_missing_key_ring_leaf_and_confirms_read_write_access()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultDataProtectionTests", Guid.NewGuid().ToString("N"));
        var privateRoot = Path.Combine(root, "private");
        var keyRing = Path.Combine(privateRoot, "keys");
        Directory.CreateDirectory(privateRoot);
        try
        {
            var resolvedPath = DataProtectionKeyRing.EnsurePersistentDirectory(keyRing, Path.Combine(root, "wwwroot"));

            Assert.True(Directory.Exists(keyRing));
            Assert.Equal(Path.GetFullPath(keyRing), resolvedPath);
            Assert.Empty(Directory.EnumerateFileSystemEntries(keyRing));
        }
        finally
        {
            var fullRoot = Path.GetFullPath(root);
            var tempBase = Path.GetFullPath(Path.GetTempPath());
            if (fullRoot.StartsWith(tempBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, true);
        }
    }

    [Theory]
    [InlineData("RD")]
    [InlineData("WD")]
    public void Production_fails_closed_when_the_key_ring_is_not_readable_or_writable(string permission)
    {
        if (!OperatingSystem.IsWindows()) return;

        var root = Path.Combine(Path.GetTempPath(), "PocketVaultDataProtectionTests", Guid.NewGuid().ToString("N"));
        var keyRing = Path.Combine(root, "keys");
        Directory.CreateDirectory(keyRing);
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("The test process has no Windows SID.");
        try
        {
            RunIcacls(keyRing, "/deny", $"*{sid}:({permission})");

            Assert.Throws<InvalidOperationException>(() => DataProtectionKeyRing.EnsurePersistentDirectory(keyRing, Path.Combine(root, "wwwroot")));
        }
        finally
        {
            RunIcacls(keyRing, "/remove:d", $"*{sid}");
            var fullRoot = Path.GetFullPath(root);
            var tempBase = Path.GetFullPath(Path.GetTempPath());
            if (fullRoot.StartsWith(tempBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, true);
        }
    }

    [Fact]
    public void Production_does_not_create_a_missing_private_parent()
    {
        var root = Path.Combine(Path.GetTempPath(), "PocketVaultDataProtectionTests", Guid.NewGuid().ToString("N"));
        var keyRing = Path.Combine(root, "private", "keys");
        try
        {
            Assert.Throws<InvalidOperationException>(() => DataProtectionKeyRing.EnsurePersistentDirectory(keyRing, Path.Combine(root, "wwwroot")));
            Assert.False(Directory.Exists(root));
        }
        finally
        {
            var fullRoot = Path.GetFullPath(root);
            var tempBase = Path.GetFullPath(Path.GetTempPath());
            if (fullRoot.StartsWith(tempBase, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                Directory.Delete(fullRoot, true);
        }
    }

    private static void RunIcacls(string path, string operation, string accountAndPermission)
    {
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo("icacls.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add(path);
        process.StartInfo.ArgumentList.Add(operation);
        process.StartInfo.ArgumentList.Add(accountAndPermission);
        Assert.True(process.Start());
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "Could not set or remove the temporary key-ring ACL test rule.");
    }
}
