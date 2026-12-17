// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Win32.SafeHandles;

namespace PocketVault.Web.Hosting;

internal static class DataProtectionKeyRing
{
    private const string DirectoryUnavailableMessage = "PocketVault Web cannot access its persistent Data Protection key ring.";

    public static string? ResolvePath(string? configuredPath, bool isProduction, string contentRootPath, string webRootPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            if (isProduction) throw new InvalidOperationException("PocketVault Web requires persistent Data Protection keys in Production.");
            return null;
        }

        var contentRoot = NormalizeFullPath(contentRootPath);
        var path = NormalizeFullPath(Path.GetFullPath(configuredPath, contentRoot));
        if (!isProduction) return path;

        return EnsureOutsideWebRoot(path, webRootPath);
    }

    public static string EnsurePersistentDirectory(string path, string webRootPath)
    {
        string? probePath = null;
        Exception? operationFailure = null;
        try
        {
            path = EnsureOutsideWebRoot(path, webRootPath);
            var parent = Path.GetDirectoryName(path);
            if (parent is null || !Directory.Exists(parent))
                throw new DirectoryNotFoundException("The private parent directory must already exist.");
            Directory.CreateDirectory(path);

            // Volta a resolver após a criação para impedir configurar uma junction que aponte para a pasta pública.
            path = EnsureOutsideWebRoot(path, webRootPath);
            foreach (var keyFile in Directory.EnumerateFiles(path, "key-*.xml", SearchOption.TopDirectoryOnly))
            {
                using var existingKey = new FileStream(keyFile, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                existingKey.CopyTo(Stream.Null);
            }

            probePath = Path.Combine(path, $".pocketvault-keyring-{Guid.NewGuid():N}.probe");
            using (var probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 1, FileOptions.DeleteOnClose))
            {
                probe.WriteByte(0x5A);
                probe.Flush(flushToDisk: true);
                probe.Position = 0;
                if (probe.ReadByte() != 0x5A) throw new IOException("The key-ring storage probe could not be read back.");
            }

            return path;
        }
        catch (Exception exception)
        {
            operationFailure = exception;
            if (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                throw new InvalidOperationException(DirectoryUnavailableMessage, exception);
            throw;
        }
        finally
        {
            if (probePath is not null)
            {
                try
                {
                    if (File.Exists(probePath)) File.Delete(probePath);
                }
                catch (Exception cleanupException)
                {
                    if (operationFailure is null) throw new InvalidOperationException(DirectoryUnavailableMessage, cleanupException);
                }
            }
        }
    }

    private static string EnsureOutsideWebRoot(string path, string webRootPath)
    {
        path = ResolveExistingLinks(NormalizeFullPath(path));
        var webRoot = ResolveExistingLinks(NormalizeFullPath(webRootPath));
        var relativePath = Path.GetRelativePath(webRoot, path);
        var parentPrefix = $"..{Path.DirectorySeparatorChar}";
        if (relativePath == "." || (!Path.IsPathRooted(relativePath)
            && relativePath != ".."
            && !relativePath.StartsWith(parentPrefix, StringComparison.Ordinal)))
            throw new InvalidOperationException("PocketVault Web Data Protection keys must be stored outside the public web root.");

        return path;
    }

    public static void VerifyProvider(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        try
        {
            var protector = provider.CreateProtector("PocketVault.Web", "StartupReadiness", "v1");
            var probe = Guid.NewGuid().ToString("N");
            if (!string.Equals(protector.Unprotect(protector.Protect(probe)), probe, StringComparison.Ordinal))
                throw new CryptographicException("The Data Protection readiness probe did not round-trip.");
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException(DirectoryUnavailableMessage, exception);
        }
    }

    private static string ResolveExistingLinks(string path)
    {
        var fullPath = NormalizeFullPath(path);
        var root = Path.GetPathRoot(fullPath)
            ?? throw new InvalidOperationException("PocketVault Web Data Protection path is invalid.");
        var current = root;
        foreach (var part in fullPath[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            var directory = new DirectoryInfo(current);
            var targetPath = directory.LinkTarget is null ? null : directory.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            if (targetPath is not null)
            {
                current = NormalizeFullPath(targetPath);
                continue;
            }

            try
            {
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("PocketVault Web Data Protection path could not be resolved safely.");
                if (OperatingSystem.IsWindows()) current = GetFinalDirectoryPath(current);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        return NormalizeFullPath(current);
    }

    private static string NormalizeFullPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows()) return fullPath;

        if (fullPath.StartsWith(@"\\.\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("PocketVault Web Data Protection path uses an unsupported device namespace.");

        if (fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            fullPath = @"\\" + fullPath[8..];
        else if (fullPath.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
        {
            fullPath = fullPath[4..];
            if (fullPath.Length < 3 || !char.IsAsciiLetter(fullPath[0]) || fullPath[1] != ':'
                || !Path.IsPathFullyQualified(fullPath))
                throw new InvalidOperationException("PocketVault Web Data Protection path uses an unsupported device namespace.");
        }

        return Path.GetFullPath(fullPath);
    }

    private static string GetFinalDirectoryPath(string path)
    {
        using var handle = CreateFile(path, 0x80, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, 3,
            0x02000000, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new IOException("The Data Protection path could not be resolved.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));

        var buffer = new StringBuilder(512);
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0) throw new IOException("The Data Protection path could not be resolved.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        if (length >= buffer.Capacity)
        {
            buffer = new StringBuilder(checked((int)length + 1));
            length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
            if (length == 0 || length >= buffer.Capacity)
                throw new IOException("The Data Protection path could not be resolved.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        }

        return NormalizeFullPath(buffer.ToString());
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, FileShare share,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint pathLength, uint flags);
}
