// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Input;

namespace PocketVault.UnitTests;

public sealed class WindowActivityTests
{
    [Fact]
    public void StationaryMouseClickResetsTheAutoLockInactivityPeriod()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var window = new PocketVault.App.MainWindow { DataContext = fixture.Shell };

                fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(50);
                window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = UIElement.PreviewMouseDownEvent,
                    Source = window
                });

                fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(50);
                WpfTestHost.Pump(fixture.Shell.EvaluateAutoLockAsync());

                Assert.True(fixture.Shell.IsUnlocked);
            }
            finally
            {
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }
}
