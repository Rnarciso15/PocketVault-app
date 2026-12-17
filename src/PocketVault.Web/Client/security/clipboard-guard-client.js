// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Best-effort bridge to the local PocketVault ClipboardGuard app: asks it to remove
// the newest Windows Clipboard History (Win+V) entry right after a password is copied. The guard
// app is an optional improvement — its absence, a slow reply, or any other failure must never
// block or fail the copy the user already has, only fall back to today's plain notice. This
// module never sends the copied value itself: the request body is empty, because the guard app
// identifies the entry to remove by "most recently timestamped", not by content.
const DEFAULT_PORT = 51823;
const DEFAULT_TIMEOUT_MS = 1500;

export function createClipboardGuardClient(deps = {}) {
    const fetchImpl = deps.fetch ?? (typeof fetch === "undefined" ? null : fetch);
    const port = deps.port ?? DEFAULT_PORT;
    const timeoutMs = deps.timeoutMs ?? DEFAULT_TIMEOUT_MS;

    return {
        async clearRecentClipboardHistory() {
            if (typeof fetchImpl !== "function") return false;
            try {
                const response = await fetchImpl(`http://localhost:${port}/clear-recent-clipboard-history`, {
                    method: "POST",
                    mode: "cors",
                    signal: AbortSignal.timeout(timeoutMs)
                });
                return response.ok;
            } catch {
                return false;
            }
        }
    };
}
