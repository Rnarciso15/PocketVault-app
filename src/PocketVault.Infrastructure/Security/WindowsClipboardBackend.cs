// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using PocketVault.Core.Security;

namespace PocketVault.Infrastructure.Security;

/// <summary>Minimal Win32 clipboard adapter. It deliberately never logs clipboard content.</summary>
public sealed class WindowsClipboardBackend : IClipboardBackend
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    // Clearing the clipboard does not remove a value from Clipboard History (Win+V) or the cloud
    // clipboard. These formats are the documented way to keep a secret out of both; they must be
    // published while the clipboard is open.
    private readonly IWindowsClipboardNativeApi _nativeApi;
    private readonly Func<IntPtr> _ownerWindowHandleProvider;

    public WindowsClipboardBackend(Func<IntPtr> ownerWindowHandleProvider)
        : this(NativeWindowsClipboardApi.Instance, ownerWindowHandleProvider) { }

    internal WindowsClipboardBackend(IWindowsClipboardNativeApi nativeApi, Func<IntPtr> ownerWindowHandleProvider)
    {
        _nativeApi = nativeApi ?? throw new ArgumentNullException(nameof(nativeApi));
        _ownerWindowHandleProvider = ownerWindowHandleProvider ?? throw new ArgumentNullException(nameof(ownerWindowHandleProvider));
    }

    public long SequenceNumber => _nativeApi.GetClipboardSequenceNumber();

    public long SetText(ReadOnlySpan<char> value)
    {
        var ownerWindowHandle = _ownerWindowHandleProvider();
        if (ownerWindowHandle == IntPtr.Zero || !_nativeApi.OpenClipboard(ownerWindowHandle))
            throw new InvalidOperationException("Unable to access the clipboard.");
        IntPtr memory = IntPtr.Zero;
        IntPtr lockedMemory = IntPtr.Zero;
        IntPtr lockedPointer = IntPtr.Zero;
        char[]? copy = null;
        try
        {
            if (!_nativeApi.EmptyClipboard()) throw new InvalidOperationException("Unable to update the clipboard.");
            memory = _nativeApi.GlobalAlloc(GmemMoveable, (nuint)((value.Length + 1) * sizeof(char)));
            if (memory == IntPtr.Zero) throw new OutOfMemoryException();
            lockedPointer = _nativeApi.GlobalLock(memory);
            if (lockedPointer == IntPtr.Zero) throw new InvalidOperationException("Unable to write to the clipboard.");
            lockedMemory = memory;
            copy = value.ToArray();
            Marshal.Copy(copy, 0, lockedPointer, copy.Length);
            Marshal.WriteInt16(lockedPointer, copy.Length * sizeof(char), 0);
            Array.Clear(copy);
            copy = null;
            if (_nativeApi.SetClipboardData(CfUnicodeText, memory) == IntPtr.Zero) throw new InvalidOperationException("Unable to update the clipboard.");
            memory = IntPtr.Zero; // Clipboard now owns this allocation.
            ExcludeFromClipboardHistory();
        }
        finally
        {
            try
            {
                if (copy is not null) Array.Clear(copy);
            }
            finally
            {
                try
                {
                    if (lockedPointer != IntPtr.Zero && memory != IntPtr.Zero)
                        WipeClipboardAllocation(lockedPointer, (value.Length + 1) * sizeof(char));
                }
                finally
                {
                    try
                    {
                        if (lockedPointer != IntPtr.Zero) _ = _nativeApi.GlobalUnlock(lockedMemory);
                    }
                    finally
                    {
                        try
                        {
                            if (memory != IntPtr.Zero) _ = _nativeApi.GlobalFree(memory);
                        }
                        finally { _ = _nativeApi.CloseClipboard(); }
                    }
                }
            }
        }

        // Read the sequence number after CloseClipboard: while open it has not settled, so a token captured
        // inside the block would never match and expiry/lock cleanup would think PocketVault lost ownership.
        return SequenceNumber;
    }

    /// <summary>
    /// Best effort: a clipboard that refuses these hints still holds the value the caller
    /// asked for, so a failure here must never fail the copy the user requested.
    /// </summary>
    private void ExcludeFromClipboardHistory()
    {
        PublishFlag(_nativeApi.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"));
        PublishFlag(_nativeApi.RegisterClipboardFormat("CanIncludeInClipboardHistory"));
        PublishFlag(_nativeApi.RegisterClipboardFormat("CanUploadToCloudClipboard"));
    }

    private void PublishFlag(uint format)
    {
        if (format == 0) return;
        var memory = _nativeApi.GlobalAlloc(GmemMoveable, sizeof(uint));
        if (memory == IntPtr.Zero) return;
        var pointer = _nativeApi.GlobalLock(memory);
        if (pointer == IntPtr.Zero) { _ = _nativeApi.GlobalFree(memory); return; }
        Marshal.WriteInt32(pointer, 0);
        _ = _nativeApi.GlobalUnlock(memory);
        if (_nativeApi.SetClipboardData(format, memory) == IntPtr.Zero) _ = _nativeApi.GlobalFree(memory);
    }

    private static void WipeClipboardAllocation(IntPtr pointer, int byteLength)
    {
        for (var offset = 0; offset < byteLength; offset++) Marshal.WriteByte(pointer, offset, 0);
    }

    public bool Clear(long expectedSequence)
    {
        var ownerWindowHandle = _ownerWindowHandleProvider();
        if (ownerWindowHandle == IntPtr.Zero || !_nativeApi.OpenClipboard(ownerWindowHandle)) return false;
        try
        {
            // While the clipboard is open another process cannot replace its contents. Check
            // again here to close the race between the caller's ownership check and OpenClipboard.
            if (SequenceNumber != expectedSequence) return false;
            return _nativeApi.EmptyClipboard();
        }
        finally { _ = _nativeApi.CloseClipboard(); }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalFree(IntPtr hMem);

    internal interface IWindowsClipboardNativeApi
    {
        bool OpenClipboard(IntPtr owner);
        bool CloseClipboard();
        bool EmptyClipboard();
        IntPtr SetClipboardData(uint format, IntPtr memory);
        IntPtr GlobalAlloc(uint flags, nuint bytes);
        IntPtr GlobalLock(IntPtr memory);
        bool GlobalUnlock(IntPtr memory);
        IntPtr GlobalFree(IntPtr memory);
        uint GetClipboardSequenceNumber();
        uint RegisterClipboardFormat(string format);
    }

    private sealed class NativeWindowsClipboardApi : IWindowsClipboardNativeApi
    {
        public static NativeWindowsClipboardApi Instance { get; } = new();
        public bool OpenClipboard(IntPtr owner) => WindowsClipboardBackend.OpenClipboard(owner);
        public bool CloseClipboard() => WindowsClipboardBackend.CloseClipboard();
        public bool EmptyClipboard() => WindowsClipboardBackend.EmptyClipboard();
        public IntPtr SetClipboardData(uint format, IntPtr memory) => WindowsClipboardBackend.SetClipboardData(format, memory);
        public IntPtr GlobalAlloc(uint flags, nuint bytes) => WindowsClipboardBackend.GlobalAlloc(flags, bytes);
        public IntPtr GlobalLock(IntPtr memory) => WindowsClipboardBackend.GlobalLock(memory);
        public bool GlobalUnlock(IntPtr memory) => WindowsClipboardBackend.GlobalUnlock(memory);
        public IntPtr GlobalFree(IntPtr memory) => WindowsClipboardBackend.GlobalFree(memory);
        public uint GetClipboardSequenceNumber() => WindowsClipboardBackend.GetClipboardSequenceNumber();
        public uint RegisterClipboardFormat(string format) => WindowsClipboardBackend.RegisterClipboardFormat(format);
    }
}
