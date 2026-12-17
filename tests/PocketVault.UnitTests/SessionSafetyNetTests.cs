// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Win32;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

public sealed class SessionSafetyNetTests
{
    [Theory]
    [InlineData(SessionSwitchReason.SessionLock, true)]
    [InlineData(SessionSwitchReason.SessionLogoff, true)]
    [InlineData(SessionSwitchReason.ConsoleDisconnect, true)]
    [InlineData(SessionSwitchReason.RemoteDisconnect, true)]
    [InlineData(SessionSwitchReason.SessionUnlock, false)]
    [InlineData(SessionSwitchReason.SessionLogon, false)]
    [InlineData(SessionSwitchReason.ConsoleConnect, false)]
    public void Only_session_events_that_take_the_user_away_lock_the_vault(SessionSwitchReason reason, bool expected) =>
        Assert.Equal(expected, SessionSafetyNet.ShouldLock(reason));

    [Theory]
    [InlineData(PowerModes.Suspend, true)]
    [InlineData(PowerModes.Resume, false)]
    [InlineData(PowerModes.StatusChange, false)]
    public void Only_suspend_locks_the_vault(PowerModes mode, bool expected) => Assert.Equal(expected, SessionSafetyNet.ShouldLock(mode));
}
