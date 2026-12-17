// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using ClipboardHistory = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using ClipboardHistoryItem = global::Windows.ApplicationModel.DataTransfer.ClipboardHistoryItem;
using ClipboardHistoryItemsResult = global::Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResult;
using ClipboardHistoryItemsResultStatus = global::Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResultStatus;

namespace PocketVault.ClipboardGuard;

/// <summary>
/// Wraps the WinRT clipboard-history APIs. Confirmed by a throwaway spike (2026-09-30) to work
/// with no foreground window at all, which is why this app can sit quietly in the tray instead of
/// needing a click per copy. Identifies the entry to remove purely by "most recent timestamp" —
/// it never reads or compares clipboard content, so the value copied on the Web page never has to
/// cross into this process to be found again.
/// </summary>
public sealed class WindowsClipboardHistoryCleaner : IClipboardHistoryCleaner
{
    public async Task<ClipboardHistoryClearResult> TryClearMostRecentEntryAsync()
    {
        ClipboardHistoryItemsResult result;
        try
        {
            result = await ClipboardHistory.GetHistoryItemsAsync();
        }
        catch (Exception)
        {
            return ClipboardHistoryClearResult.Failed;
        }

        if (result.Status == ClipboardHistoryItemsResultStatus.ClipboardHistoryDisabled)
            return ClipboardHistoryClearResult.HistoryDisabled;
        if (result.Status != ClipboardHistoryItemsResultStatus.Success)
            return ClipboardHistoryClearResult.Failed;

        ClipboardHistoryItem? mostRecent = null;
        foreach (var item in result.Items)
        {
            if (mostRecent is null || item.Timestamp > mostRecent.Timestamp) mostRecent = item;
        }
        if (mostRecent is null) return ClipboardHistoryClearResult.NoItems;

        try
        {
            return ClipboardHistory.DeleteItemFromHistory(mostRecent)
                ? ClipboardHistoryClearResult.Cleared
                : ClipboardHistoryClearResult.Failed;
        }
        catch (Exception)
        {
            return ClipboardHistoryClearResult.Failed;
        }
    }
}
