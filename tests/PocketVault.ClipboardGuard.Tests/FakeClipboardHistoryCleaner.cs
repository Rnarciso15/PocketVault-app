// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.ClipboardGuard.Tests;

internal sealed class FakeClipboardHistoryCleaner(ClipboardHistoryClearResult result) : IClipboardHistoryCleaner
{
    public int CallCount { get; private set; }

    public Task<ClipboardHistoryClearResult> TryClearMostRecentEntryAsync()
    {
        CallCount++;
        return Task.FromResult(result);
    }
}
