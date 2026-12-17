// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using PocketVault.Infrastructure.Security;

namespace PocketVault.IntegrationTests;

public sealed class WindowsClipboardMemoryWipeTests
{
    private const string SyntheticText = "synthetic-only-clipboard-probe";

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("true", false)]
    [InlineData("1", true)]
    public void RealClipboardTestOptInRequiresExactProcessValue(string? value, bool expected)
    {
        Assert.Equal(expected, ClipboardFactAttribute.HasExplicitOptIn(value));
    }

    [Fact]
    public void SetTextUsesTheProvidedOwnerAndRejectsMissingOwnerBeforeClearingClipboard()
    {
        var owner = new IntPtr(123);
        var nativeApi = new ClipboardNativeApiFake(transferSucceeds: true);
        var backend = new WindowsClipboardBackend(nativeApi, () => owner);

        try
        {
            _ = backend.SetText(SyntheticText);
            Assert.Equal(owner, nativeApi.OpenClipboardOwner);
            Assert.True(nativeApi.ClipboardEmptied);
        }
        finally { nativeApi.ReleaseTransferredAllocation(); }

        var noOwnerApi = new ClipboardNativeApiFake(transferSucceeds: true);
        var noOwnerBackend = new WindowsClipboardBackend(noOwnerApi, () => IntPtr.Zero);

        var exception = Assert.Throws<InvalidOperationException>(() => noOwnerBackend.SetText(SyntheticText));

        Assert.Equal("Unable to access the clipboard.", exception.Message);
        Assert.Equal(0, noOwnerApi.OpenClipboardCallCount);
        Assert.False(noOwnerApi.ClipboardEmptied);
        Assert.Equal(0, noOwnerApi.AllocationCount);
    }

    [Fact]
    public void ClearUsesTheProvidedOwnerAndRefusesToOpenWithoutOne()
    {
        var owner = new IntPtr(123);
        var nativeApi = new ClipboardNativeApiFake(transferSucceeds: true);
        var backend = new WindowsClipboardBackend(nativeApi, () => owner);

        Assert.True(backend.Clear(42));
        Assert.Equal(owner, nativeApi.OpenClipboardOwner);
        Assert.True(nativeApi.ClipboardEmptied);

        var noOwnerApi = new ClipboardNativeApiFake(transferSucceeds: true);
        var noOwnerBackend = new WindowsClipboardBackend(noOwnerApi, () => IntPtr.Zero);

        Assert.False(noOwnerBackend.Clear(42));
        Assert.Equal(0, noOwnerApi.OpenClipboardCallCount);
        Assert.False(noOwnerApi.ClipboardEmptied);
    }

    [Fact]
    public void FailedClipboardTransferZeroesAllocationBeforeFreeingIt()
    {
        var nativeApi = new ClipboardNativeApiFake(transferSucceeds: false);
        var backend = new WindowsClipboardBackend(nativeApi, () => new IntPtr(123));

        var exception = Assert.Throws<InvalidOperationException>(() => backend.SetText(SyntheticText));

        Assert.Equal("Unable to update the clipboard.", exception.Message);
        Assert.NotNull(nativeApi.FreedBytes);
        Assert.All(nativeApi.FreedBytes!, value => Assert.Equal((byte)0, value));
        Assert.Equal(1, nativeApi.FreeCount);
        Assert.True(nativeApi.ClipboardDataSetWhileLocked);
        Assert.False(nativeApi.AllocationFreedWhileLocked);
        Assert.False(nativeApi.ClipboardClosedWhileLocked);
        Assert.True(nativeApi.ClipboardClosed);
    }

    [Fact]
    public void FailedClipboardTransferWipesUsingExistingLockWhenRelockingWouldFail()
    {
        var nativeApi = new ClipboardNativeApiFake(transferSucceeds: false, failLockAfterFirstCall: true);
        var backend = new WindowsClipboardBackend(nativeApi, () => new IntPtr(123));

        Assert.Throws<InvalidOperationException>(() => backend.SetText(SyntheticText));

        Assert.NotNull(nativeApi.FreedBytes);
        Assert.All(nativeApi.FreedBytes!, value => Assert.Equal((byte)0, value));
        Assert.Equal(1, nativeApi.GlobalLockCount);
        Assert.True(nativeApi.ClipboardDataSetWhileLocked);
        Assert.False(nativeApi.AllocationFreedWhileLocked);
        Assert.False(nativeApi.ClipboardClosedWhileLocked);
    }

    [Fact]
    public void SuccessfulClipboardTransferRetainsOwnershipAndDoesNotFreeAllocation()
    {
        var nativeApi = new ClipboardNativeApiFake(transferSucceeds: true);
        var backend = new WindowsClipboardBackend(nativeApi, () => new IntPtr(123));

        try
        {
            var sequence = backend.SetText(SyntheticText);

            Assert.Equal(42, sequence);
            Assert.Equal(Encoding.Unicode.GetBytes(SyntheticText + '\0'), nativeApi.ReadTransferredAllocation());
            Assert.Equal(0, nativeApi.FreeCount);
            Assert.True(nativeApi.ClipboardDataSetWhileLocked);
            Assert.False(nativeApi.ClipboardClosedWhileLocked);
            Assert.True(nativeApi.ClipboardClosed);
        }
        finally { nativeApi.ReleaseTransferredAllocation(); }
    }

    private sealed class ClipboardNativeApiFake : WindowsClipboardBackend.IWindowsClipboardNativeApi
    {
        private readonly bool _transferSucceeds;
        private readonly bool _failLockAfterFirstCall;
        private int _allocationSize;
        private IntPtr _transferredAllocation;
        private bool _isLocked;

        public ClipboardNativeApiFake(bool transferSucceeds, bool failLockAfterFirstCall = false)
        {
            _transferSucceeds = transferSucceeds;
            _failLockAfterFirstCall = failLockAfterFirstCall;
        }

        public byte[]? FreedBytes { get; private set; }
        public int FreeCount { get; private set; }
        public bool ClipboardClosed { get; private set; }
        public IntPtr OpenClipboardOwner { get; private set; }
        public int OpenClipboardCallCount { get; private set; }
        public bool ClipboardEmptied { get; private set; }
        public int AllocationCount { get; private set; }
        public bool ClipboardDataSetWhileLocked { get; private set; }
        public bool AllocationFreedWhileLocked { get; private set; }
        public bool ClipboardClosedWhileLocked { get; private set; }

        public bool OpenClipboard(IntPtr owner) { OpenClipboardCallCount++; OpenClipboardOwner = owner; return true; }
        public bool EmptyClipboard() { ClipboardEmptied = true; return true; }
        public IntPtr GlobalAlloc(uint flags, nuint bytes)
        {
            AllocationCount++;
            _allocationSize = checked((int)bytes);
            return System.Runtime.InteropServices.Marshal.AllocHGlobal(_allocationSize);
        }

        public int GlobalLockCount { get; private set; }
        public IntPtr GlobalLock(IntPtr memory)
        {
            GlobalLockCount++;
            if (_failLockAfterFirstCall && GlobalLockCount > 1) return IntPtr.Zero;
            _isLocked = true;
            return memory;
        }
        public bool GlobalUnlock(IntPtr memory)
        {
            _isLocked = false;
            return true;
        }
        public IntPtr SetClipboardData(uint format, IntPtr memory)
        {
            if (format != 13) return IntPtr.Zero;
            ClipboardDataSetWhileLocked = _isLocked;
            if (!_transferSucceeds) return IntPtr.Zero;
            _transferredAllocation = memory;
            return memory;
        }

        public uint RegisterClipboardFormat(string format) => 0;

        public bool CloseClipboard()
        {
            ClipboardClosedWhileLocked = _isLocked;
            ClipboardClosed = true;
            return true;
        }

        public IntPtr GlobalFree(IntPtr memory)
        {
            FreeCount++;
            AllocationFreedWhileLocked = _isLocked;
            FreedBytes = new byte[_allocationSize];
            System.Runtime.InteropServices.Marshal.Copy(memory, FreedBytes, 0, _allocationSize);
            System.Runtime.InteropServices.Marshal.FreeHGlobal(memory);
            if (memory == _transferredAllocation) _transferredAllocation = IntPtr.Zero;
            return IntPtr.Zero;
        }

        public uint GetClipboardSequenceNumber() => 42;

        public byte[] ReadTransferredAllocation()
        {
            var bytes = new byte[_allocationSize];
            System.Runtime.InteropServices.Marshal.Copy(_transferredAllocation, bytes, 0, _allocationSize);
            return bytes;
        }

        public void ReleaseTransferredAllocation()
        {
            if (_transferredAllocation != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(_transferredAllocation);
            _transferredAllocation = IntPtr.Zero;
        }
    }
}
