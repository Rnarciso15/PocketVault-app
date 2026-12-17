// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Input;

namespace PocketVault.App.Presentation;

/// <summary>Um dos três passos da primeira utilização.</summary>
public sealed record FirstStepItem(string Title, bool IsDone)
{
    /// <summary>Texto lido pelo leitor de ecrã: o estado vai no nome, não só num ícone.</summary>
    public string AutomationText => IsDone ? $"{Title}. Feito." : $"{Title}. Por fazer.";
    public string Mark => IsDone ? "✓" : "○";
}

/// <summary>
/// Lista curta no ecrã inicial de um cofre ainda vazio (guia de qualidade §3): criar o cofre, guardar o kit, adicionar ou importar a
/// primeira palavra-passe. O estado vem sempre do cofre (nada é guardado à parte) e a lista desaparece sozinha quando o cofre deixa
/// de estar vazio ou enquanto o passo obrigatório do kit está à frente.
/// </summary>
public sealed class FirstStepsViewModel : ObservableViewModel
{
    private readonly Func<bool> _isUnlocked;
    private readonly Func<bool> _hasKit;
    private readonly Func<int> _entryCount;
    private readonly Func<bool> _kitSetupRequired;

    public FirstStepsViewModel(Func<bool> isUnlocked, Func<bool> hasKit, Func<int> entryCount, Func<bool> kitSetupRequired,
        ICommand goToKit, ICommand addEntry, ICommand importEntries)
    {
        _isUnlocked = isUnlocked; _hasKit = hasKit; _entryCount = entryCount; _kitSetupRequired = kitSetupRequired;
        GoToKitCommand = goToKit; AddEntryCommand = addEntry; ImportCommand = importEntries;
    }

    public ICommand GoToKitCommand { get; }
    public ICommand AddEntryCommand { get; }
    public ICommand ImportCommand { get; }

    public IReadOnlyList<FirstStepItem> Steps =>
    [
        new("Criar o cofre", true),
        new("Guardar o kit de recuperação", _hasKit()),
        new("Adicionar ou importar a primeira palavra-passe", _entryCount() > 0),
    ];

    public bool KitPending => !_hasKit();
    public bool IsVisible => _isUnlocked() && !_kitSetupRequired() && _entryCount() == 0;

    public void Refresh() { Changed(nameof(Steps)); Changed(nameof(KitPending)); Changed(nameof(IsVisible)); }
}
