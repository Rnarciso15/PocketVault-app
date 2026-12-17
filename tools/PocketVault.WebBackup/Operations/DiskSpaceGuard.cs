// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.WebBackup.Operations;

public sealed class InsufficientDiskSpaceException : IOException
{
    public InsufficientDiskSpaceException() : base("The configured operation needs more free disk space than is currently available.") { }
}

public static class DiskSpaceGuard
{
    public const long DefaultReserveBytes = 67_108_864;

    public static long GetRequiredBytes(long payloadBytes, long reserveBytes)
    {
        if (payloadBytes < 0) throw new ArgumentOutOfRangeException(nameof(payloadBytes));
        if (reserveBytes < 0) throw new ArgumentOutOfRangeException(nameof(reserveBytes));
        return checked(payloadBytes + reserveBytes);
    }

    public static void RequireAvailable(string directory, long payloadBytes, long reserveBytes = DefaultReserveBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var required = GetRequiredBytes(payloadBytes, reserveBytes);
        var root = Path.GetPathRoot(Path.GetFullPath(directory));
        if (string.IsNullOrWhiteSpace(root)) throw new IOException("The operation volume could not be identified.");
        var drive = new DriveInfo(root);
        if (!drive.IsReady) throw new IOException("The operation volume is not ready.");
        ValidateAvailable(required, drive.AvailableFreeSpace);
    }

    public static void ValidateAvailable(long requiredBytes, long availableBytes)
    {
        if (requiredBytes < 0) throw new ArgumentOutOfRangeException(nameof(requiredBytes));
        if (availableBytes < 0) throw new ArgumentOutOfRangeException(nameof(availableBytes));
        if (availableBytes < requiredBytes) throw new InsufficientDiskSpaceException();
    }
}
