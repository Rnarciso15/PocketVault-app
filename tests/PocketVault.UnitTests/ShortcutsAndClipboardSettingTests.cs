// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Input;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Security;

namespace PocketVault.UnitTests;

/// <summary>
/// The shortcuts page and the configurable clipboard lifetime. Both are small; both have one
/// way of going quietly wrong, and that is what these pin.
/// </summary>
public sealed class ShortcutsAndClipboardSettingTests
{
    [Fact]
    public void EveryCatalogueEntryIsAShortcutTheWindowAccepts()
    {
        Assert.NotEmpty(ShortcutCatalog.All);
        foreach (var shortcut in ShortcutCatalog.All)
            Assert.True(MainWindow.IsShortcut(shortcut.Key, shortcut.Modifiers), $"{shortcut.Gesture} is listed but not dispatched.");
    }

    [Fact]
    public void TheCatalogueStillDescribesExactlyTheKeysThatWorkedBefore()
    {
        // The list as it was hard-coded in MainWindow before it moved into the catalogue, plus
        // Ctrl+K, which the redesign added as an alias of Ctrl+F.
        (ModifierKeys Modifiers, Key Key)[] expected =
        [
            (ModifierKeys.Control, Key.L),
            (ModifierKeys.Control, Key.K),
            (ModifierKeys.Control, Key.F),
            (ModifierKeys.Control, Key.N),
            (ModifierKeys.Control, Key.Enter),
            (ModifierKeys.Control, Key.S),
            (ModifierKeys.Control, Key.G),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.N),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.A),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.C),
            (ModifierKeys.None, Key.Escape)
        ];

        Assert.Equal(expected.Length, ShortcutCatalog.All.Count);
        foreach (var (modifiers, key) in expected)
            Assert.True(MainWindow.IsShortcut(key, modifiers));
    }

    [Fact]
    public void NoShortcutIsASingleUnmodifiedCharacterKeyOrUsesCtrlAlt()
    {
        // WCAG 2.1.4 e AltGr (= Ctrl+Alt no teclado português): só Esc vale sem modificador e nenhum atalho usa Alt.
        foreach (var shortcut in ShortcutCatalog.All)
        {
            if (shortcut.Key != Key.Escape) Assert.NotEqual(ModifierKeys.None, shortcut.Modifiers);
            Assert.False(shortcut.Modifiers.HasFlag(ModifierKeys.Alt), shortcut.Gesture);
            Assert.True(shortcut.Key == Key.Escape || shortcut.Modifiers.HasFlag(ModifierKeys.Control), shortcut.Gesture);
        }
    }

    [Fact]
    public void ShortcutsAvoidTheCombinationsTheOperatingSystemAndNotesEditorReserve()
    {
        // Reservadas pelo Windows/Explorador/IME ou pelo editor Markdown: Ctrl+Alt+Del, Ctrl+Shift+Esc, Alt+Tab, Win+x, Ctrl+B/I/E/H, Ctrl+Shift+D (duplicar nota).
        var reserved = new HashSet<string> { "Ctrl + B", "Ctrl + I", "Ctrl + E", "Ctrl + H", "Ctrl + Shift + D", "Ctrl + Shift + Esc", "Ctrl + W", "Ctrl + T" };
        Assert.DoesNotContain(ShortcutCatalog.All, s => reserved.Contains(s.Gesture));
    }

    [Theory]
    [InlineData(Key.G, ModifierKeys.Control, true)]
    [InlineData(Key.N, ModifierKeys.Control | ModifierKeys.Shift, true)]
    [InlineData(Key.A, ModifierKeys.Control | ModifierKeys.Shift, true)]
    [InlineData(Key.N, ModifierKeys.Control, false)]
    [InlineData(Key.K, ModifierKeys.Control, false)]
    public void OnlyThePageOpeningShortcutsAreSuppressedInTextFields(Key key, ModifierKeys modifiers, bool suppressedInTextFields)
        => Assert.Equal(suppressedInTextFields, MainWindow.IsNavigationShortcut(key, modifiers));

    [Fact]
    public void KeysOutsideTheCatalogueAreStillIgnored()
    {
        Assert.False(MainWindow.IsShortcut(Key.S, ModifierKeys.None));
        Assert.False(MainWindow.IsShortcut(Key.G, ModifierKeys.None));          // nunca uma tecla de caractere isolada
        Assert.False(MainWindow.IsShortcut(Key.K, ModifierKeys.None));          // o «K» isolado não é atalho; é Ctrl + K
        Assert.False(MainWindow.IsShortcut(Key.L, ModifierKeys.None));          // modifier matters
        Assert.False(MainWindow.IsShortcut(Key.C, ModifierKeys.Control));       // Ctrl+C is not Ctrl+Shift+C
        Assert.False(MainWindow.IsShortcut(Key.Escape, ModifierKeys.Control));
    }

    [Fact]
    public void EveryShortcutIsDescribedForSomeoneReadingThePage()
    {
        foreach (var shortcut in ShortcutCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(shortcut.Gesture));
            Assert.False(string.IsNullOrWhiteSpace(shortcut.Action));
            Assert.False(string.IsNullOrWhiteSpace(shortcut.Availability));
        }
        Assert.Equal(ShortcutCatalog.All.Count, ShortcutCatalog.All.Select(s => s.Gesture).Distinct().Count());
    }

    [Fact]
    public void AVaultWrittenBeforeThisSettingExistedKeepsTheOldThirtySeconds()
    {
        // The property is positional-with-a-default precisely so an older vault, whose private
        // metadata has no such field, deserialises to the behaviour it always had.
        var legacy = new AutoLockSettings(5, false);

        Assert.Equal(30, legacy.ClipboardSeconds);
        Assert.Equal(TimeSpan.FromSeconds(30), legacy.ClipboardLifetime);
        legacy.Validate();
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void ApprovedLifetimesValidate(int seconds)
    {
        var settings = new AutoLockSettings(5, false, seconds);
        settings.Validate();
        Assert.Equal(TimeSpan.FromSeconds(seconds), settings.ClipboardLifetime);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-30)]
    [InlineData(45)]
    [InlineData(3600)]
    public void UnapprovedLifetimesAreRefusedBeforeTheyReachTheClipboard(int seconds)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new AutoLockSettings(5, false, seconds).Validate());
        Assert.Equal(nameof(AutoLockSettings.ClipboardSeconds), error.ParamName);
    }

    [Fact]
    public void EveryApprovedLifetimeIsAcceptedByTheClipboardServiceItself()
    {
        // ClipboardOwnershipService refuses anything over five minutes. The two limits have to
        // agree, or a setting the user can pick would throw at the moment they copy.
        foreach (var seconds in AutoLockSettings.ApprovedClipboardSeconds)
        {
            Assert.InRange(seconds, 1, 300);
            new AutoLockSettings(5, false, seconds).Validate();
        }
    }

    [Fact]
    public async Task ACopyUsesTheLifetimeTheUserJustSavedInSeguranca()
    {
        // The whole point of routing the lifetime through a function: this is the path a user
        // actually takes, and the next copy has to honour it without anything being rebuilt.
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        fixture.Shell.Security.ClipboardClearAfterSeconds = 120;
        await fixture.Shell.Security.ApplyAsync();

        fixture.Shell.Generator.GenerateCommand.Execute(null);
        await ((AsyncRelayCommand)fixture.Shell.Generator.CopyCommand).ExecuteAsync();

        Assert.Equal(TimeSpan.FromSeconds(120), fixture.Clipboard.LastLifetime);
    }

    [Fact]
    public async Task WithoutTouchingTheSettingACopyStillLastsThirtySeconds()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        fixture.Shell.Generator.GenerateCommand.Execute(null);
        await ((AsyncRelayCommand)fixture.Shell.Generator.CopyCommand).ExecuteAsync();

        Assert.Equal(TimeSpan.FromSeconds(30), fixture.Clipboard.LastLifetime);
    }

    [Fact]
    public void ChangingTheLifetimeDoesNotDisturbTheLockTimeout()
    {
        var settings = new AutoLockSettings(15, true, 120);
        settings.Validate();

        Assert.Equal(15, settings.Minutes);
        Assert.True(settings.LockOnMinimize);
        Assert.Equal(TimeSpan.FromMinutes(15), settings.Timeout);
    }
}
