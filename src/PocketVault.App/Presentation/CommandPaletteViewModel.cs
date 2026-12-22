// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Uma linha da paleta: uma ação do produto ou uma password a abrir. Nunca transporta a password.</summary>
public sealed record PaletteItem(string Title, string Hint, bool IsEntry, Func<Task> Run)
{
    public string AutomationText => Hint.Length == 0 ? Title : $"{Title}. {Hint}";
}

/// <summary>
/// Paleta de comandos (Ctrl+K, guia de qualidade §3): pesquisa passwords pelo nome e executa as ações principais só com o
/// teclado. Só vê o que a lista já mostra (nome e utilizador); não lê nem copia segredos e fecha-se ao bloquear.
/// </summary>
public sealed class CommandPaletteViewModel : ObservableViewModel
{
    public const int MaxEntries = 8;
    private readonly Func<bool> _isUnlocked;
    private readonly Func<IReadOnlyList<PaletteItem>> _actions;
    private readonly Func<IReadOnlyList<(Guid Id, string Name, string Username)>> _entries;
    private readonly Func<Guid, Task> _openEntry;
    private bool _isOpen;
    private string _query = "";
    private int _selectedIndex;

    public CommandPaletteViewModel(Func<bool> isUnlocked, Func<IReadOnlyList<PaletteItem>> actions,
        Func<IReadOnlyList<(Guid Id, string Name, string Username)>> entries, Func<Guid, Task> openEntry)
    {
        _isUnlocked = isUnlocked; _actions = actions; _entries = entries; _openEntry = openEntry;
        OpenCommand = new RelayCommand(_ => Open());
        CloseCommand = new RelayCommand(_ => Close());
        RunSelectedCommand = new AsyncRelayCommand(_ => RunSelectedAsync(), _ => IsOpen && Results.Count > 0);
    }

    public ObservableCollection<PaletteItem> Results { get; } = [];
    public RelayCommand OpenCommand { get; }
    public RelayCommand CloseCommand { get; }
    public AsyncRelayCommand RunSelectedCommand { get; }
    public bool IsOpen { get => _isOpen; private set { if (Set(ref _isOpen, value)) RunSelectedCommand.NotifyCanExecuteChanged(); } }
    public string Query { get => _query; set { if (Set(ref _query, value ?? "")) Refresh(); } }
    public int SelectedIndex { get => _selectedIndex; set => Set(ref _selectedIndex, Results.Count == 0 ? 0 : Math.Clamp(value, 0, Results.Count - 1)); }
    public bool HasResults => Results.Count > 0;
    public string EmptyText => Loc.Get("CommandPalette_NadaEncontrado");
    /// <summary>Lido pelo leitor de ecrã quando a lista muda.</summary>
    public string Summary => Results.Count == 0 ? Loc.Get("CommandPalette_NadaEncontrado") : Results.Count == 1 ? Loc.Get("CommandPalette_1Resultado") : Loc.Get("CommandPalette_0Resultados", Results.Count);

    public void Open()
    {
        if (!_isUnlocked()) return;
        _query = ""; Changed(nameof(Query));
        IsOpen = true; Refresh();
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false; _query = ""; Changed(nameof(Query)); Results.Clear(); Changed(nameof(HasResults)); Changed(nameof(Summary));
    }

    public void Move(int delta) { if (Results.Count != 0) SelectedIndex = (SelectedIndex + delta + Results.Count) % Results.Count; }

    public async Task RunSelectedAsync()
    {
        if (!IsOpen || Results.Count == 0) return;
        var item = Results[Math.Clamp(SelectedIndex, 0, Results.Count - 1)];
        Close();                       // fecha primeiro: a ação pode abrir um editor por cima
        await item.Run();
    }

    private void Refresh()
    {
        Results.Clear();
        if (!IsOpen) return;
        var query = Fold(_query.Trim());
        foreach (var action in _actions()) if (query.Length == 0 || Fold(action.Title).Contains(query, StringComparison.Ordinal)) Results.Add(action);
        if (query.Length != 0)
            foreach (var entry in _entries().Where(e => Fold(e.Name).Contains(query, StringComparison.Ordinal) || Fold(e.Username).Contains(query, StringComparison.Ordinal))
                         .OrderBy(e => Fold(e.Name), StringComparer.Ordinal).Take(MaxEntries))
            {
                var id = entry.Id;
                Results.Add(new PaletteItem(Loc.Get("CommandPalette_Abrir0", entry.Name), entry.Username, true, () => _openEntry(id)));
            }
        SelectedIndex = 0;
        Changed(nameof(HasResults)); Changed(nameof(Summary)); RunSelectedCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Sem maiúsculas nem acentos, para «palavra» encontrar «Palavra» e «cópia» encontrar «copia».</summary>
    internal static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }
}
