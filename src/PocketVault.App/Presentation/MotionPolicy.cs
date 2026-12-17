// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PocketVault.App.Presentation;

/// <summary>
/// Decides whether the interface animates, and runs storyboards without ever being in the way. Motion is off when Windows'
/// "show animations" setting is off (<see cref="SystemParameters.ClientAreaAnimation"/>, WPF's `prefers-reduced-motion`)
/// or under software rendering. Everything here is decoration: no storyboard is awaited, gates input or runs on a path that
/// protects a secret (the shell zeroes the vault key before the lock storyboard starts).
/// </summary>
public static class MotionPolicy
{
    private static bool? _override;

    /// <summary>Lets a test pin the decision; production never sets it.</summary>
    public static void OverrideForTests(bool? enabled) => _override = enabled;

    public static bool IsEnabled => _override ?? (SystemParameters.ClientAreaAnimation && RenderCapability.Tier > 0);

    /// <summary>Starts a storyboard, or applies its end state and completes immediately when motion is disabled.</summary>
    public static void Run(Storyboard? storyboard, FrameworkElement target, Action? onCompleted = null)
    {
        if (storyboard is null) { onCompleted?.Invoke(); return; }

        if (!IsEnabled)
        {
            storyboard.Begin(target, isControllable: true);
            storyboard.SkipToFill(target);
            if (onCompleted is null)
            {
                storyboard.Stop(target);
                storyboard.Remove(target);
            }
            else onCompleted();
            return;
        }

        if (onCompleted is not null)
        {
            void Handler(object? sender, EventArgs e)
            {
                storyboard.Completed -= Handler;
                onCompleted();
            }
            storyboard.Completed += Handler;
        }

        storyboard.Begin(target, isControllable: true);
    }
}
