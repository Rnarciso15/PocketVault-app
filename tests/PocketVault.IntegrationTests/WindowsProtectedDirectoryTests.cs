// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PocketVault.Infrastructure.Storage;

namespace PocketVault.IntegrationTests;

public sealed class WindowsProtectedDirectoryTests
{
    [Fact]
    public void OpenSyntheticRoot_RejectsReparsePointInAncestor()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        var outside = fixture.CreateDirectory("outside");
        var link = Path.Combine(fixture.BasePath, "linked-parent");
        CreateDirectoryLink(link, outside);
        var protectedPath = Path.Combine(link, "PocketVault");

        var exception = Assert.Throws<IOException>(() =>
            WindowsProtectedDirectory.OpenSyntheticRootForTests(protectedPath, WindowsProtectedRootKind.Persistent));

        Assert.DoesNotContain(outside, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(protectedPath));
    }

    [Fact]
    public void OpenDirectory_RejectsReparsePointComponent()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        var outside = fixture.CreateDirectory("outside");
        var marker = Path.Combine(outside, "marker.txt");
        File.WriteAllText(marker, "synthetic");
        CreateDirectoryLink(Path.Combine(fixture.RootPath, "linked"), outside);

        var exception = Assert.Throws<IOException>(() => root.OpenDirectory("linked"));

        Assert.DoesNotContain(outside, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("synthetic", File.ReadAllText(marker));
    }

    [Fact]
    public void OpenFile_RejectsFileWithHardLinkOutsideRoot()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        var outsideLink = Path.Combine(fixture.BasePath, "outside-hardlink.bin");
        using (var created = root.CreateFile("inside.bin"))
        using (var stream = new FileStream(created, FileAccess.Write))
        {
            stream.WriteByte(0x5A);
        }

        if (!CreateHardLinkW(outsideLink, Path.Combine(fixture.RootPath, "inside.bin"), IntPtr.Zero))
        {
            throw new IOException("Não foi possível criar o hard link sintético.", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        }

        var exception = Assert.Throws<IOException>(() => root.OpenFile("inside.bin"));

        Assert.DoesNotContain(fixture.BasePath, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(outsideLink));
    }

    [Fact]
    public void OpenFileHandle_AllowsHardLinkCreationForItsLifetime()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        using (var created = root.CreateFile("inside.bin"))
        {
            using var stream = new FileStream(created, FileAccess.Write);
            stream.WriteByte(0x5A);
        }

        var outsideLink = Path.Combine(fixture.BasePath, "racing-hardlink.bin");
        bool createdLink;
        using (root.OpenFile("inside.bin", FileAccess.ReadWrite))
        {
            createdLink = CreateHardLinkW(outsideLink, Path.Combine(fixture.RootPath, "inside.bin"), IntPtr.Zero);
        }

        Assert.True(createdLink);
        Assert.Equal([0x5A], File.ReadAllBytes(outsideLink));
    }

    [Fact]
    public void NativeExclusiveHandle_DoesNotPreventHardLinkCreationFromSeparateProcess()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        var target = Path.Combine(fixture.RootPath, "exclusive-target.bin");
        var outsideLink = Path.Combine(fixture.BasePath, "exclusive-hardlink.bin");
        File.WriteAllBytes(target, [0x5A]);

        int exitCode;
        string output;
        using (var exclusive = CreateFileW(
            target,
            GenericRead | GenericWrite,
            shareMode: 0,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint,
            IntPtr.Zero))
        {
            Assert.False(exclusive.IsInvalid);

            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "fsutil.exe"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("hardlink");
            startInfo.ArgumentList.Add("create");
            startInfo.ArgumentList.Add(outsideLink);
            startInfo.ArgumentList.Add(target);
            using var child = Process.Start(startInfo);
            Assert.NotNull(child);
            Assert.True(child.WaitForExit(5000), "fsutil hard-link probe timed out.");
            output = child.StandardOutput.ReadToEnd() + child.StandardError.ReadToEnd();
            exitCode = child.ExitCode;
            Assert.True(File.Exists(outsideLink), output);
        }

        Assert.Equal(0, exitCode);
        Assert.Equal([0x5A], File.ReadAllBytes(outsideLink));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void CreateTemporaryDirectory_CreatesProtectedDaclForCurrentUser()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var tempBase = fixture.OpenRoot();
        using var tempRoot = WindowsProtectedDirectory.CreatePrivateTemporaryRootForTests(tempBase, "private-session");
        using var handle = tempRoot.DuplicateDirectoryHandleForTests();

        var error = GetSecurityInfo(
            handle,
            SeFileObject,
            DaclSecurityInformation,
            out _,
            out _,
            out var dacl,
            out _,
            out var descriptor);
        if (error != 0)
        {
            throw new System.ComponentModel.Win32Exception((int)error);
        }

        try
        {
            Assert.NotEqual(IntPtr.Zero, dacl);
            Assert.True(GetSecurityDescriptorControl(descriptor, out var control, out _));
            Assert.NotEqual(0, control & SeDaclProtected);
            Assert.True(GetAclInformation(dacl, out var aclInfo, (uint)Marshal.SizeOf<AclSizeInformation>(), AclSizeInformationClass));
            Assert.Equal(1u, aclInfo.AceCount);
            Assert.True(GetAce(dacl, 0, out var ace));

            var aceFlags = Marshal.ReadByte(ace, 1);
            var accessMask = unchecked((uint)Marshal.ReadInt32(ace, sizeof(uint)));
            var aceSid = new SecurityIdentifier(IntPtr.Add(ace, sizeof(uint) * 2));
            var currentSid = WindowsIdentity.GetCurrent().User;

            Assert.Equal((byte)(0x01 | 0x02), aceFlags);
            Assert.Equal(FileAllAccess, accessMask);
            Assert.Equal(currentSid, aceSid);
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    [Theory]
    [InlineData("..\\outside.txt")]
    [InlineData("nested\\outside.txt")]
    [InlineData("/outside.txt")]
    [InlineData("C:\\outside.txt")]
    [InlineData("file:stream")]
    [InlineData(".")]
    [InlineData("")]
    public void CreateFile_RejectsNonBasename(string name)
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();

        Assert.Throws<ArgumentException>(() => root.CreateFile(name));
        Assert.False(File.Exists(Path.Combine(fixture.BasePath, "outside.txt")));
    }

    [Fact]
    public void OpenDirectory_HandlePreventsPathReplacementAndCreateRemainsRooted()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        root.CreateDirectory("child").Dispose();
        using var child = root.OpenDirectory("child");
        var outside = fixture.CreateDirectory("outside");

        var moveException = Record.Exception(() => Directory.Move(
            Path.Combine(fixture.RootPath, "child"), Path.Combine(fixture.BasePath, "moved-child")));
        Assert.NotNull(moveException);

        root.Dispose();
        using var created = child.CreateFile("inside.txt");
        using (var stream = new FileStream(created, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write("inside-root");
            writer.Flush();
        }

        Assert.True(File.Exists(Path.Combine(fixture.RootPath, "child", "inside.txt")));
        Assert.False(File.Exists(Path.Combine(outside, "inside.txt")));
    }

    [Fact]
    public async Task CreateFile_RacingDisposeNeverUsesClosedDirectoryHandle()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        var root = fixture.OpenRoot();

        var operation = Task.Run(() =>
        {
            for (var index = 0; index < 128; index++)
            {
                try
                {
                    using var file = root.CreateFile($"race-{index}.tmp");
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
            }
        });

        root.Dispose();
        await operation;

        Assert.Throws<ObjectDisposedException>(() => root.CreateFile("after-dispose.tmp"));
    }

    [Fact]
    public async Task CreateFile_HoldsSafeHandleReferenceAcrossDispose()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        var root = fixture.OpenRoot();
        using var leaseAcquired = new ManualResetEventSlim();
        using var continueOperation = new ManualResetEventSlim();

        try
        {
            var operation = Task.Run(() => root.CreateFileWhileLeaseHeldForTests("held.txt", () =>
            {
                leaseAcquired.Set();
                continueOperation.Wait();
            }));

            Assert.True(leaseAcquired.Wait(TimeSpan.FromSeconds(5)), "The filesystem operation did not acquire its handle lease.");
            root.Dispose();
            continueOperation.Set();
            using var file = await operation;

            Assert.True(File.Exists(Path.Combine(fixture.RootPath, "held.txt")));
        }
        finally
        {
            continueOperation.Set();
            root.Dispose();
        }
    }

    [Fact]
    public async Task RelativeCreate_RacingDirectoryReplacementStaysWithinOpenedRoot()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        using var child = root.CreateDirectory("child");
        var originalPath = Path.Combine(fixture.RootPath, "child");
        var movedPath = Path.Combine(fixture.BasePath, "moved-child");
        using var start = new ManualResetEventSlim();

        var replacement = Task.Run(() =>
        {
            start.Wait();
            try
            {
                Directory.Move(originalPath, movedPath);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        });
        var creation = Task.Run(() =>
        {
            start.Wait();
            return child.CreateFile("raced.txt");
        });

        start.Set();
        using var created = await creation;
        var moved = await replacement;

        Assert.False(moved);
        Assert.True(File.Exists(Path.Combine(originalPath, "raced.txt")));
        Assert.False(File.Exists(Path.Combine(movedPath, "raced.txt")));
    }

    [Fact]
    public void AuthorizedFactories_KeepPersistentAndTemporaryKindsDistinct()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var persistent = fixture.OpenRoot(WindowsProtectedRootKind.Persistent);
        using var temporary = fixture.OpenRoot(WindowsProtectedRootKind.TemporarySession);

        Assert.Equal(WindowsProtectedRootKind.Persistent, persistent.Kind);
        Assert.Equal(WindowsProtectedRootKind.TemporarySession, temporary.Kind);
        Assert.NotEqual(persistent.Kind, temporary.Kind);
    }

    [Fact]
    public void PrivateTemporaryRoot_SupportsHandleRelativeFileLifecycleAndPreservesSiblingMarker()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var parent = fixture.OpenRoot(WindowsProtectedRootKind.TemporarySession);
        using var temporary = WindowsProtectedDirectory.CreatePrivateTemporaryRootForTests(parent, "private-session");
        using var outside = parent.CreateDirectory("outside");
        using (var marker = outside.CreateFile("marker.txt"))
        using (var writer = new StreamWriter(new FileStream(marker, FileAccess.Write)))
        {
            writer.Write("outside marker");
        }

        using (var created = temporary.CreateFile("draft.txt"))
        using (var writer = new StreamWriter(new FileStream(created, FileAccess.Write)))
        {
            writer.Write("synthetic temporary data");
        }

        using (var opened = temporary.OpenFile("draft.txt"))
        using (var reader = new StreamReader(new FileStream(opened, FileAccess.Read)))
        {
            Assert.Equal("synthetic temporary data", reader.ReadToEnd());
        }

        Assert.Equal(["draft.txt"], temporary.ListFiles());

        temporary.RenameFile("draft.txt", "renamed.txt");

        Assert.Equal(["renamed.txt"], temporary.ListFiles());
        temporary.DeleteFile("renamed.txt");
        Assert.Empty(temporary.ListFiles());

        using var preservedMarker = outside.OpenFile("marker.txt");
        using var markerReader = new StreamReader(new FileStream(preservedMarker, FileAccess.Read));
        Assert.Equal("outside marker", markerReader.ReadToEnd());
    }

    [Fact]
    public void PrivateTemporaryRoot_OpenDirectoryRejectsJunctionWithoutTouchingOutsideMarker()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var parent = fixture.OpenRoot(WindowsProtectedRootKind.TemporarySession);
        using var temporary = WindowsProtectedDirectory.CreatePrivateTemporaryRootForTests(parent, "private-session");
        using var outside = parent.CreateDirectory("outside");
        using (var marker = outside.CreateFile("marker.txt"))
        using (var writer = new StreamWriter(new FileStream(marker, FileAccess.Write)))
        {
            writer.Write("outside marker");
        }

        var junctionPath = Path.Combine(fixture.RootPath, "private-session", "linked-outside");
        CreateDirectoryLink(junctionPath, Path.Combine(fixture.RootPath, "outside"));

        var exception = Assert.Throws<IOException>(() => temporary.OpenDirectory("linked-outside"));

        Assert.DoesNotContain(fixture.RootPath, exception.Message, StringComparison.OrdinalIgnoreCase);
        using var preservedMarker = outside.OpenFile("marker.txt");
        using var markerReader = new StreamReader(new FileStream(preservedMarker, FileAccess.Read));
        Assert.Equal("outside marker", markerReader.ReadToEnd());
    }

    [Fact]
    public void RenameFile_MovesContentsAndRemovesSource()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        WriteSyntheticFile(root, "source.bin", "synthetic contents");

        root.RenameFile("source.bin", "renamed.bin");

        Assert.False(File.Exists(Path.Combine(fixture.RootPath, "source.bin")));
        Assert.Equal("synthetic contents", File.ReadAllText(Path.Combine(fixture.RootPath, "renamed.bin")));
    }

    [Fact]
    public void RenameFile_RefusesExistingDestinationWithoutOverwritingEitherFile()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        WriteSyntheticFile(root, "source.bin", "source contents");
        WriteSyntheticFile(root, "destination.bin", "destination contents");

        Assert.Throws<IOException>(() => root.RenameFile("source.bin", "destination.bin"));

        Assert.Equal("source contents", File.ReadAllText(Path.Combine(fixture.RootPath, "source.bin")));
        Assert.Equal("destination contents", File.ReadAllText(Path.Combine(fixture.RootPath, "destination.bin")));
    }

    [Fact]
    public void DeleteFile_RemovesOnlyNamedFileAndPreservesOutsideMarker()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        WriteSyntheticFile(root, "remove.bin", "remove me");
        var outside = fixture.CreateDirectory("outside");
        var marker = Path.Combine(outside, "marker.txt");
        File.WriteAllText(marker, "outside marker");

        root.DeleteFile("remove.bin");

        Assert.False(File.Exists(Path.Combine(fixture.RootPath, "remove.bin")));
        Assert.Equal("outside marker", File.ReadAllText(marker));
    }

    [Fact]
    public void DeleteFile_RefusesReparsePointLeaf()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        var outside = fixture.CreateDirectory("outside");
        var marker = Path.Combine(outside, "marker.txt");
        File.WriteAllText(marker, "outside marker");
        CreateDirectoryLink(Path.Combine(fixture.RootPath, "linked"), outside);

        Assert.Throws<IOException>(() => root.DeleteFile("linked"));

        Assert.Equal("outside marker", File.ReadAllText(marker));
        Assert.True((File.GetAttributes(Path.Combine(fixture.RootPath, "linked")) & FileAttributes.ReparsePoint) != 0);
    }

    [Fact]
    public void ListFiles_ReturnsOnlyImmediateFilesInDeterministicOrderWithoutFollowingJunctions()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        WriteSyntheticFile(root, "z.txt", "z");
        WriteSyntheticFile(root, "a.txt", "a");
        Directory.CreateDirectory(Path.Combine(fixture.RootPath, "nested"));
        File.WriteAllText(Path.Combine(fixture.RootPath, "nested", "nested.txt"), "nested");
        var outside = fixture.CreateDirectory("outside");
        File.WriteAllText(Path.Combine(outside, "outside.txt"), "outside");
        CreateDirectoryLink(Path.Combine(fixture.RootPath, "linked"), outside);

        var files = root.ListFiles();

        Assert.Equal(["a.txt", "z.txt"], files);
    }

    [Fact]
    public void ListFiles_ReturnsEmptyListForEmptyDirectory()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();

        Assert.Empty(root.ListFiles());
    }

    [Fact]
    public void ListFiles_PaginatesBeyondNativeBufferAndReturnsEveryFileInOrdinalOrder()
    {
        RequireWindows();
        using var fixture = new SyntheticDirectoryFixture();
        using var root = fixture.OpenRoot();
        const int fileCount = 2_000;

        for (var index = 0; index < fileCount; index++)
        {
            WriteSyntheticFile(root, $"item-{index:D4}.txt", "x");
        }

        var files = root.ListFiles();

        Assert.Equal(fileCount, files.Count);
        Assert.Equal("item-0000.txt", files[0]);
        Assert.Equal("item-1999.txt", files[^1]);
        Assert.Equal(files.Order(StringComparer.Ordinal), files);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL)]
    public void ValidateDirectoryEnumerationProgress_RejectsZeroAndAcceptsPositiveByteCount(ulong bytesReturned)
    {
        if (bytesReturned == 0)
        {
            Assert.Throws<IOException>(() => WindowsFileSystemNative.ValidateDirectoryEnumerationProgress(bytesReturned));
            return;
        }

        WindowsFileSystemNative.ValidateDirectoryEnumerationProgress(bytesReturned);
    }

    private static void WriteSyntheticFile(WindowsProtectedDirectory root, string basename, string contents)
    {
        using var handle = root.CreateFile(basename);
        using var stream = new FileStream(handle, FileAccess.Write);
        using var writer = new StreamWriter(stream);
        writer.Write(contents);
    }

    private static void RequireWindows()
    {
        Assert.True(OperatingSystem.IsWindows(), "This native filesystem boundary is Windows-only.");
    }

    private static void CreateDirectoryLink(string linkPath, string targetPath)
    {
        Directory.CreateDirectory(linkPath);
        using var handle = CreateFileW(
            linkPath,
            GenericWrite,
            FileShareRead | FileShareWrite | FileShareDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new IOException("Não foi possível abrir a pasta sintética para criar a junction.", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        }

        var substituteName = "\\??\\" + Path.GetFullPath(targetPath);
        var printName = Path.GetFullPath(targetPath);
        var substituteBytes = Encoding.Unicode.GetBytes(substituteName);
        var printBytes = Encoding.Unicode.GetBytes(printName);
        var pathBytes = new byte[substituteBytes.Length + sizeof(char) + printBytes.Length + sizeof(char)];
        Buffer.BlockCopy(substituteBytes, 0, pathBytes, 0, substituteBytes.Length);
        Buffer.BlockCopy(printBytes, 0, pathBytes, substituteBytes.Length + sizeof(char), printBytes.Length);

        var reparseDataLength = checked((ushort)(8 + pathBytes.Length));
        var reparseBuffer = new byte[8 + reparseDataLength];
        WriteUInt32(reparseBuffer, 0, MountPointReparseTag);
        WriteUInt16(reparseBuffer, 4, reparseDataLength);
        WriteUInt16(reparseBuffer, 8, 0);
        WriteUInt16(reparseBuffer, 10, checked((ushort)substituteBytes.Length));
        WriteUInt16(reparseBuffer, 12, checked((ushort)(substituteBytes.Length + sizeof(char))));
        WriteUInt16(reparseBuffer, 14, checked((ushort)printBytes.Length));
        Buffer.BlockCopy(pathBytes, 0, reparseBuffer, 16, pathBytes.Length);

        if (!DeviceIoControl(handle, FsctlSetReparsePoint, reparseBuffer, (uint)reparseBuffer.Length, null, 0, out _, IntPtr.Zero))
        {
            throw new IOException("Não foi possível criar a junction sintética.", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        }
    }

    private static void WriteUInt16(byte[] bytes, int offset, ushort value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, offset, sizeof(ushort));

    private static void WriteUInt32(byte[] bytes, int offset, uint value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, offset, sizeof(uint));

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint FileShareDelete = 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FsctlSetReparsePoint = 0x000900A4;
    private const uint MountPointReparseTag = 0xA0000003;
    private const uint SeFileObject = 1;
    private const uint DaclSecurityInformation = 0x00000004;
    private const ushort SeDaclProtected = 0x1000;
    private const uint AclSizeInformationClass = 2;
    private const uint FileAllAccess = 0x001F01FF;

    [StructLayout(LayoutKind.Sequential)]
    private struct AclSizeInformation
    {
        public uint AceCount;
        public uint AclBytesInUse;
        public uint AclBytesFree;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        byte[]? inBuffer,
        uint inBufferSize,
        byte[]? outBuffer,
        uint outBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);

    [DllImport("advapi32.dll", SetLastError = false)]
    private static extern uint GetSecurityInfo(
        SafeFileHandle handle,
        uint objectType,
        uint securityInformation,
        out IntPtr owner,
        out IntPtr group,
        out IntPtr dacl,
        out IntPtr sacl,
        out IntPtr securityDescriptor);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSecurityDescriptorControl(IntPtr securityDescriptor, out ushort control, out uint revision);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetAclInformation(IntPtr acl, out AclSizeInformation information, uint informationLength, uint informationClass);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetAce(IntPtr acl, uint aceIndex, out IntPtr ace);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private sealed class SyntheticDirectoryFixture : IDisposable
    {
        public SyntheticDirectoryFixture()
        {
            BasePath = Path.Combine(Path.GetTempPath(), $"PocketVault-directory-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(BasePath);
            RootPath = Path.Combine(BasePath, "protected");
            Directory.CreateDirectory(RootPath);
        }

        public string BasePath { get; }
        public string RootPath { get; }

        public string CreateDirectory(string name)
        {
            var path = Path.Combine(BasePath, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public WindowsProtectedDirectory OpenRoot(WindowsProtectedRootKind kind = WindowsProtectedRootKind.TemporarySession) =>
            WindowsProtectedDirectory.OpenSyntheticRootForTests(RootPath, kind);

        public void Dispose()
        {
            try
            {
                DeleteSyntheticTree(BasePath);
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (IOException)
            {
                // Test cleanup is best-effort; native handles are disposed by each test.
            }
        }

        private static void DeleteSyntheticTree(string path)
        {
            if (!Directory.Exists(path) && !File.Exists(path))
            {
                return;
            }

            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    Directory.Delete(path, recursive: false);
                }
                else
                {
                    File.Delete(path);
                }

                return;
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(path))
                {
                    DeleteSyntheticTree(child);
                }

                Directory.Delete(path, recursive: false);
                return;
            }

            File.Delete(path);
        }
    }
}
