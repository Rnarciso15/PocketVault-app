// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Configuration;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PocketVault.WebBackup.Retention;

public sealed record RetentionExecutionResult(bool Applied, int DeletedCount, RetentionPlan Plan);

public sealed class RetentionExecutor(RetentionPlanner planner)
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenAlways = 4;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint FileAttributeReparsePoint = 0x00000400;

    public async Task<RetentionExecutionResult> ExecuteAsync(string directory, RetentionPolicy policy, bool apply,
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(planner);
        var root = Path.GetFullPath(directory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("The backup directory does not exist.");
        RetentionPlanner.EnsureNoReparsePoints(root);
        var lockPath = Path.Combine(root, ".pv-retention.lock");
        await using var lease = await AcquireLockAsync(lockPath, cancellationToken).ConfigureAwait(false);
        var plan = await planner.PlanAsync(root, policy, nowUtc, cancellationToken).ConfigureAwait(false);
        if (!apply) return new RetentionExecutionResult(false, 0, plan);

        var verifiedKeepCount = 0;
        foreach (var item in plan.Kept)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Matches(item) || !await IsValidAsync(item.Path, cancellationToken).ConfigureAwait(false))
                throw new IOException("A preserved recovery bundle changed or failed verification; retention was cancelled.");
            verifiedKeepCount++;
        }
        if (verifiedKeepCount == 0) throw new InvalidOperationException("Retention cannot delete files without a verified survivor.");

        var deleted = 0;
        foreach (var item in plan.DeleteCandidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Matches(item) || !await IsValidAsync(item.Path, cancellationToken).ConfigureAwait(false))
                continue;
            File.Delete(item.Path);
            deleted++;
        }
        return new RetentionExecutionResult(true, deleted, plan);
    }

    private async Task<bool> IsValidAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var evidence = await planner.VerifyRecoverySetAsync(path, cancellationToken).ConfigureAwait(false);
            return evidence.CryptographicIntegrityValid && evidence.IsRecoveryValidated;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return false; }
    }

    private static bool Matches(RetentionItem item)
    {
        var info = new FileInfo(item.Path);
        return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0
            && info.Length == item.Length && info.LastWriteTimeUtc == item.LastWriteUtc;
    }

    private static async Task<RetentionLockLease> AcquireLockAsync(string path, CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                EnsureLockPathIsSafe(path);
                var handle = CreateFileW(path, GenericRead | GenericWrite, 0, IntPtr.Zero, OpenAlways,
                    FileAttributeNormal | FileFlagOpenReparsePoint, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    handle.Dispose();
                    throw new IOException("The retention lock could not be acquired.", new Win32Exception(Marshal.GetLastWin32Error()));
                }
                if (!GetFileInformationByHandle(handle, out var information))
                {
                    handle.Dispose();
                    throw new IOException("The retention lock could not be inspected.", new Win32Exception(Marshal.GetLastWin32Error()));
                }
                if ((information.FileAttributes & FileAttributeReparsePoint) != 0)
                {
                    handle.Dispose();
                    throw new InvalidOperationException("The retention lock path is not a regular file.");
                }
                return new RetentionLockLease(handle);
            }
            catch (IOException) when (DateTime.UtcNow - started < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public static void EnsureLockPathIsSafe(string path)
    {
        if (Directory.Exists(path)) throw new InvalidOperationException("The retention lock path is not a regular file.");
        if (!File.Exists(path)) return;
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidOperationException("The retention lock path is not a regular file.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private sealed class RetentionLockLease(SafeFileHandle handle) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            handle.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
