// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// The one rule the lock animation must not break: the vault key is gone before anything is
/// told a lock happened.
/// </summary>
/// <remarks>
/// The shutter storyboard starts from <c>IsUnlocked</c> and the shell's <c>Locked</c> event, both fired
/// inside <see cref="ShellViewModel.LockAsync"/>. These tests pin the ordering so the interface never
/// animates over a live key.
/// </remarks>
public sealed class LockMotionOrderingTests
{
    [Fact]
    public async Task TheSessionIsAlreadyRevokedWhenTheLockedEventFires()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var session = fixture.Sessions.Current;
        Assert.NotNull(session);
        Assert.True(session.IsUnlocked);

        // The session object itself, not the shell property: the shell nulls its reference
        // before notifying, so reading that would prove nothing about the key.
        bool? unlockedAtNotification = null;
        fixture.Shell.Locked += (_, _) => unlockedAtNotification = session.IsUnlocked;

        await fixture.Shell.LockAsync();

        Assert.False(unlockedAtNotification ?? true);
    }

    [Fact]
    public async Task TheSessionIsAlreadyRevokedWhenIsUnlockedTurnsFalse()
    {
        // The window listens to this property, not to the event, so it needs its own guarantee.
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var session = fixture.Sessions.Current;
        Assert.NotNull(session);

        bool? sessionStillOpen = null;
        fixture.Shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.IsUnlocked) && sessionStillOpen is null)
                sessionStillOpen = session.IsUnlocked;
        };

        await fixture.Shell.LockAsync();

        Assert.False(sessionStillOpen ?? true);
    }

    [Fact]
    public async Task LockingTwiceIsStillHarmless()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        await fixture.Shell.LockAsync();
        await fixture.Shell.LockAsync();

        Assert.False(fixture.Shell.IsUnlocked);
    }

    [Fact]
    public void MotionCanBeTurnedOffAndBackOn()
    {
        WpfTestHost.Run(() =>
        {
            // Windows' own animation setting decides this in production; the override exists so a
            // test can assert both branches without changing a machine-wide setting.
            try
            {
                MotionPolicy.OverrideForTests(false);
                Assert.False(MotionPolicy.IsEnabled);
                MotionPolicy.OverrideForTests(true);
                Assert.True(MotionPolicy.IsEnabled);
            }
            finally { MotionPolicy.OverrideForTests(null); }
        });
    }

    [Fact]
    public void RunWithoutAStoryboardStillCompletes()
    {
        // Creating a WPF element needs an STA thread; the assertion itself does not.
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
        // Callers use the completion callback to drop blur and reset transforms. If it were
        // skipped when there is nothing to animate, a layer would stay blurred forever.
        var ran = false;
        MotionPolicy.Run(null, new System.Windows.Controls.Grid(), () => ran = true);
        Assert.True(ran);
            }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
