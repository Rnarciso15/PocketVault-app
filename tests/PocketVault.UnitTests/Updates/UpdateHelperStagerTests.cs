// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using PocketVault.Infrastructure.Updates;

namespace PocketVault.UnitTests.Updates;

public sealed class UpdateHelperStagerTests
{
    [Fact]
    public void Stage_RemovesHelperDirectoryWhenOpeningSourceFails()
    {
        var version = "1.2.3+stage-" + Guid.NewGuid().ToString("N");
        var source = Path.Combine(Path.GetTempPath(), "PocketVault-stage-source-" + Guid.NewGuid().ToString("N") + ".exe");
        var versionDirectory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        File.WriteAllBytes(source, [0x50, 0x56, 0x45, 0x58]);
        try
        {
            using var sourceLock = new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Throws<IOException>(() => UpdateHelperStager.Stage(source, version));
            Assert.False(Directory.Exists(versionDirectory));
        }
        finally
        {
            File.Delete(source);
            if (Directory.Exists(versionDirectory)) TestDirectory.Delete(versionDirectory);
        }
    }

    [Fact]
    public void Stage_RemovesNewEmptyDirectoriesWhenInitialDirectoryValidationFails()
    {
        var version = "1.2.3+validation-" + Guid.NewGuid().ToString("N");
        var source = Path.Combine(Path.GetTempPath(), "PocketVault-stage-source-" + Guid.NewGuid().ToString("N") + ".exe");
        var versionDirectory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        File.WriteAllBytes(source, [0x50, 0x56, 0x45, 0x58]);
        try
        {
            var error = Assert.Throws<InvalidDataException>(() => UpdateHelperStager.Stage(
                source, version, _ => throw new InvalidDataException("Synthetic directory validation failure.")));

            Assert.Equal("Synthetic directory validation failure.", error.Message);
            Assert.False(Directory.Exists(versionDirectory));
        }
        finally
        {
            File.Delete(source);
            if (Directory.Exists(versionDirectory)) TestDirectory.Delete(versionDirectory);
        }
    }

    [Fact]
    public void Stage_PreservesPreexistingEmptyVersionDirectoryWhenValidationFails()
    {
        var version = "1.2.3+preserve-" + Guid.NewGuid().ToString("N");
        var source = Path.Combine(Path.GetTempPath(), "PocketVault-stage-source-" + Guid.NewGuid().ToString("N") + ".exe");
        var versionDirectory = AppDataVaultPaths.ResolveUnderRoot("updates", version);
        Directory.CreateDirectory(versionDirectory);
        File.WriteAllBytes(source, [0x50, 0x56, 0x45, 0x58]);
        try
        {
            Assert.Throws<InvalidDataException>(() => UpdateHelperStager.Stage(
                source, version, _ => throw new InvalidDataException("Synthetic directory validation failure.")));

            Assert.True(Directory.Exists(versionDirectory));
            Assert.Empty(Directory.EnumerateFileSystemEntries(versionDirectory));
        }
        finally
        {
            File.Delete(source);
            if (Directory.Exists(versionDirectory)) TestDirectory.Delete(versionDirectory);
        }
    }

    [Fact]
    public void Cleanup_IsIdempotentAndPreservesSiblingUserData()
    {
        var version = "1.2.3+cleanup-" + Guid.NewGuid().ToString("N");
        var helperDirectory = Path.Combine(AppDataVaultPaths.ResolveUnderRoot("updates", version),
            "helper-" + Guid.NewGuid().ToString("N"));
        var helperPath = Path.Combine(helperDirectory, "PocketVaultUpdateHelper.exe");
        var userFile = Path.Combine(helperDirectory, "user-data.txt");
        Directory.CreateDirectory(helperDirectory);
        File.WriteAllBytes(helperPath, [0x50, 0x56, 0x45, 0x58]);
        File.WriteAllText(userFile, "synthetic");
        try
        {
            UpdateHelperStager.Cleanup(helperPath);
            UpdateHelperStager.Cleanup(helperPath);

            Assert.True(File.Exists(userFile));
            Assert.True(Directory.Exists(helperDirectory));
        }
        finally
        {
            if (File.Exists(helperPath)) File.Delete(helperPath);
            if (File.Exists(userFile)) File.Delete(userFile);
            if (Directory.Exists(helperDirectory)) Directory.Delete(helperDirectory);
            var versionDirectory = Path.GetDirectoryName(helperDirectory)!;
            if (Directory.Exists(versionDirectory)) Directory.Delete(versionDirectory);
        }
    }

    [Fact]
    public void Cleanup_RejectsPathsOutsideAuthorizedAppDataRoot()
    {
        var outsideDirectory = Path.Combine(Path.GetTempPath(), "helper-" + Guid.NewGuid().ToString("N"));
        var outsideFile = Path.Combine(outsideDirectory, "PocketVaultUpdateHelper.exe");
        Directory.CreateDirectory(outsideDirectory);
        File.WriteAllBytes(outsideFile, [0x50, 0x56, 0x45, 0x58]);
        try
        {
            UpdateHelperStager.Cleanup(outsideFile);

            Assert.True(File.Exists(outsideFile));
        }
        finally { TestDirectory.Delete(outsideDirectory); }
    }
}
