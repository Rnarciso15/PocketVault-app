// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;

namespace PocketVault.Core.Persistence;

/// <summary>
/// Diz se o processo corre com identidade de pacote MSIX (instalação pela Microsoft Store).
/// Só leitura (kernel32); não toca no Registry nem em ficheiros.
/// </summary>
public static class PackageIdentity
{
    private const int ErrorInsufficientBuffer = 122;

    private static readonly Lazy<bool> Cached = new(() => Detect(QueryPackageFullName));

    public static bool IsPackaged => Cached.Value;

    /// <summary>Separado para teste. <c>GetCurrentPackageFullName</c> devolve 15700 (APPMODEL_ERROR_NO_PACKAGE) sem pacote e 122 com pacote.</summary>
    public static bool Detect(Func<int> queryPackageFullName)
    {
        ArgumentNullException.ThrowIfNull(queryPackageFullName);
        if (!OperatingSystem.IsWindows()) return false;
        try { return queryPackageFullName() is ErrorInsufficientBuffer or 0; }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private static int QueryPackageFullName()
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, null);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);
}
