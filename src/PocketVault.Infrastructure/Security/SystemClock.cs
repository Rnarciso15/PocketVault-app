// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;

namespace PocketVault.Infrastructure.Security;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public long GetTimestamp() => System.Diagnostics.Stopwatch.GetTimestamp();
    public TimeSpan GetElapsedTime(long timestamp) => System.Diagnostics.Stopwatch.GetElapsedTime(timestamp);
}
