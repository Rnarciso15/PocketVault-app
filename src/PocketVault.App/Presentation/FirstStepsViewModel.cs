// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Input;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Um dos três passos da primeira utilização.</summary>
public sealed record FirstStepItem(string Title, bool IsDone)
{
    /// <summary>Texto lido pelo leitor de ecrã: o estado vai no nome, não só num ícone.</summary>
    public string AutomationText => IsDone ? Loc.Get("FirstSteps_0Feito", Title) : Loc.Get("FirstSteps_0PorFazer", Title);
    public string Mark => IsDone ? "✓" : "○";
}

/// <summary>
/// Lista curta no ecrã inicial de um cofre ainda vazio (guia de qualidade §3): criar o cofre, guardar o kit, adicionar ou importar a
/// primeira password. O estado vem sempre do cofre (nada é guardado à parte) e a lista desaparece sozinha quando o cofre deixa
/// de estar vazio ou enquanto o passo obrigatório do kit está à frente.
/// </summary>
public sealed class FirstStepsViewModel : ObservableViewModel
{
    private readonly Func<bool> _isUnlocked;
    private readonly Func<bool> _hasKit;
    private readonly Func<int> _entryCount;
    private readonly Func<bool> _kitSetupRequired;
    private readonly Func<bool> _isDismissed;
    private readonly Action _persistDismiss;
    private bool _dismissed;

    public FirstStepsViewModel(Func<bool> isUnlocked, Func<bool> hasKit, Func<int> entryCount, Func<bool> kitSetupRequired,
        ICommand goToKit, ICommand addEntry, ICommand importEntries, Func<bool>? isDismissed = null, Action? persistDismiss = null)
    {
        _isDismissed = isDismissed ?? (() => false); _persistDismiss = persistDismiss ?? (() => { });
        _dismissed = _isDismissed();
        DismissCommand = new RelayCommand(_ => Dismiss());
        _isUnlocked = isUnlocked; _hasKit = hasKit; _entryCount = entryCount; _kitSetupRequired = kitSetupRequired;
        GoToKitCommand = goToKit; AddEntryCommand = addEntry; ImportCommand = importEntries;
    }

    public ICommand GoToKitCommand { get; }
    public ICommand AddEntryCommand { get; }
    public ICommand ImportCommand { get; }
    /// <summary>Fecha a nota para sempre neste computador (o utilizador pode não querer importar nada).</summary>
    public ICommand DismissCommand { get; }

    private void Dismiss() { _dismissed = true; try { _persistDismiss(); } catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException) { } Refresh(); }

    public IReadOnlyList<FirstStepItem> Steps =>
    [
        new(Loc.Get("FirstSteps_CriarOCofre"), true),
        new(Loc.Get("FirstSteps_GuardarOKitDeRecuperacao"), _hasKit()),
        new(Loc.Get("FirstSteps_AdicionarOuImportarAPrimeira"), _entryCount() > 0),
    ];

    public bool KitPending => !_hasKit();
    public bool IsVisible => !_dismissed && _isUnlocked() && !_kitSetupRequired() && _entryCount() == 0;

    public void Refresh() { Changed(nameof(Steps)); Changed(nameof(KitPending)); Changed(nameof(IsVisible)); }
}
