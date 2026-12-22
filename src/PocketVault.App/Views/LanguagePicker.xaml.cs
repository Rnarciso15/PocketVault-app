// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using PocketVault.App.Localization;

namespace PocketVault.App.Views;

/// <summary>Um idioma da lista do seletor: o nome é o do próprio idioma (endónimo) e não muda com a interface.</summary>
public sealed record LanguageOption(AppLanguage Language, string DisplayName);

/// <summary>Seletor de idioma da interface (ADR-0107): usado no primeiro passo do tutorial e em Definições › Geral.</summary>
public partial class LanguagePicker : System.Windows.Controls.UserControl
{
    private static readonly LanguageOption[] Options =
    [
        new(AppLanguage.PortuguesePortugal, "Português (Portugal)"),
        new(AppLanguage.English, "English"),
    ];

    private bool _syncing;

    public LanguagePicker()
    {
        InitializeComponent();
        Choices.ItemsSource = Options;
        Sync();
        Loaded += (_, _) => Loc.LanguageChanged += Sync;
        Unloaded += (_, _) => Loc.LanguageChanged -= Sync;
    }

    private void Sync()
    {
        // O evento é estático e pode chegar de outra thread (ou de uma janela já fechada): só se toca no controlo na sua própria thread.
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(Sync); return; }
        _syncing = true;
        try { Choices.SelectedItem = Options.First(option => option.Language == Loc.Language); }
        finally { _syncing = false; }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || Choices.SelectedItem is not LanguageOption option) return;
        Loc.SetLanguage(option.Language);
    }
}
