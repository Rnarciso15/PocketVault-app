// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.ClipboardGuard;

/// <summary>
/// Removes the newest entry from Windows Clipboard History (Win+V) — never the whole history,
/// and never anything about what that entry actually contains.
/// </summary>
public interface IClipboardHistoryCleaner
{
    Task<ClipboardHistoryClearResult> TryClearMostRecentEntryAsync();
}

public enum ClipboardHistoryClearResult
{
    Cleared,
    HistoryDisabled,
    NoItems,
    Failed,
}
