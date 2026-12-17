// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;

namespace PocketVault.Infrastructure.Windows;

/// <summary>
/// Writes a Windows shortcut, including the identity that makes pinning behave.
/// </summary>
/// <remarks>
/// <c>WScript.Shell</c> cannot set <c>System.AppUserModel.ID</c>, without which the Start Menu entry,
/// the pinned taskbar button and the running window are unrelated to Windows; hence the interop.
/// The shell also records the volume serial in the <c>.lnk</c> (not reliable, so the shortcut is
/// repaired at startup). x64 only.
/// </remarks>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class ShellLink
{
    private const int MaxPath = 260;

    /// <summary>
    /// Identifies the application to Windows: taskbar grouping, pinning, and toasts.
    /// </summary>
    /// <remarks>
    /// Deliberately not derived from the install path, so it survives the drive letter changing.
    /// </remarks>
    public const string AppUserModelId = "PocketVault.Portable";

    public static void Create(string shortcutPath, string targetPath, string workingDirectory,
        string description, string iconPath, string appUserModelId)
    {
        var link = (IShellLinkW)new ShellLinkCoClass();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDirectory);
            // Truncated because the shell silently rejects a longer description.
            link.SetDescription(description.Length > 259 ? description[..259] : description);
            if (!string.IsNullOrWhiteSpace(iconPath)) link.SetIconLocation(iconPath, 0);

            if (!string.IsNullOrWhiteSpace(appUserModelId) && link is IPropertyStore store)
                SetAppUserModelId(store, appUserModelId);

            ((IPersistFile)link).Save(shortcutPath, fRemember: true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>Where an existing shortcut points, or null when it cannot be read.</summary>
    public static string? ReadTarget(string shortcutPath)
    {
        if (!File.Exists(shortcutPath)) return null;
        var link = (IShellLinkW)new ShellLinkCoClass();
        try
        {
            ((IPersistFile)link).Load(shortcutPath, 0);
            var buffer = new char[MaxPath];
            link.GetPath(buffer, buffer.Length, IntPtr.Zero, 0);
            var path = new string(buffer).TrimEnd('\0');
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch (COMException) { return null; }
        catch (IOException) { return null; }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    private static void SetAppUserModelId(IPropertyStore store, string id)
    {
        var key = new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
        var value = new PropVariant { ValueType = VT_LPWSTR, Pointer = Marshal.StringToCoTaskMemUni(id) };
        try
        {
            store.SetValue(ref key, ref value);
            store.Commit();
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    /// <summary>
    /// Tells Windows which application this process is, before any window exists.
    /// </summary>
    /// <remarks>
    /// Process-local and leaves nothing behind, so it runs on every start regardless of whether
    /// the user integrated this computer.
    /// </remarks>
    public static void DeclareProcessIdentity()
    {
        try { SetCurrentProcessExplicitAppUserModelID(AppUserModelId); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    /// <summary>Volume serial and label for the volume a path sits on, or nulls if unavailable.</summary>
    public static (string? Serial, string? Label) DescribeVolume(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return (null, null);
            if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;

            var label = new System.Text.StringBuilder(261);
            var fileSystem = new System.Text.StringBuilder(261);
            if (!GetVolumeInformationW(root, label, label.Capacity, out var serial, out _, out _, fileSystem, fileSystem.Capacity))
                return (null, null);

            return ($"{serial >> 16:X4}-{serial & 0xFFFF:X4}", label.ToString());
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private const ushort VT_LPWSTR = 31;

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPArray)] char[] file, int maxPath, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPArray)] char[] name, int maxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPArray)] char[] dir, int maxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPArray)] char[] args, int maxArgs);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPArray)] char[] iconPath, int maxPath, out int iconIndex);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? fileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    /// <summary>
    /// A PROPVARIANT, sized for x64: the 8-byte header is followed by a 16-byte union.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort ValueType;
        public ushort Reserved1, Reserved2, Reserved3;
        public IntPtr Pointer;
        public IntPtr Padding;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationW(
        string rootPathName,
        System.Text.StringBuilder volumeNameBuffer, int volumeNameSize,
        out uint volumeSerialNumber, out uint maximumComponentLength, out uint fileSystemFlags,
        System.Text.StringBuilder fileSystemNameBuffer, int fileSystemNameSize);
}
