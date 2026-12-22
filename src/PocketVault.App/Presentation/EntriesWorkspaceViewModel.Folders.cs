// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Localization;
namespace PocketVault.App.Presentation;

/// <summary>Uma linha da página Pastas: uma pasta e as suas entradas, ou as entradas sem pasta.</summary>
public sealed record FolderRowItem(string Name, int Count, bool IsUnfiled)
{
    public string Subtitle => Loc.Plural(Count, "Folders_PasswordsOne", "Folders_PasswordsMany");

    public string AccessibleName => $"{Name}, {Subtitle}";

    public bool CanRename => !IsUnfiled;
}

public sealed partial class EntriesWorkspaceViewModel
{
    private string _folderSearch = "";

    public string FolderSearch { get => _folderSearch; set { if (Set(ref _folderSearch, value ?? "")) RefreshFolderRows(); } }

    /// <summary>
    /// As pastas por nome e, no fim, as entradas sem pasta. Só existe o que as entradas dizem: uma
    /// pasta nasce com a primeira entrada que a usa e desaparece com a última.
    /// </summary>
    public IReadOnlyList<FolderRowItem> FolderRows
    {
        get
        {
            var query = FolderSearch.Trim();
            bool Matches(string name) => query.Length == 0 || name.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            var rows = CategorySummaries
                .Where(category => IsFolder(category) && Matches(category.Name))
                .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(category => new FolderRowItem(category.Name, category.Count, IsUnfiled: false))
                .ToList();
            var unfiled = CategorySummaries.FirstOrDefault(category => category.Name == Loc.Get("EntriesWorkspace_SemPasta"));
            if (unfiled is { Count: > 0 } && Matches(unfiled.Name)) rows.Add(new FolderRowItem(unfiled.Name, unfiled.Count, IsUnfiled: true));
            return rows;
        }
    }

    public int FolderCount => CategorySummaries.Count(IsFolder);
    public bool HasFolderRows => FolderRows.Count > 0;
    /// <summary>Só na primeira carga: numa atualização a lista que já está à vista fica.</summary>
    public bool ShowFolderLoading => IsLoadingVisible && CategorySummaries.Count == 0;
    public bool HasNoFolderRows => !IsLoadingVisible && !HasLoadError && !HasFolderRows;
    public bool HasNoFolderResults => HasNoFolderRows && FolderSearch.Trim().Length > 0;
    public string NoFolderRowsTitle => FolderSearch.Trim() is { Length: > 0 } query ? Loc.Get("EntriesWorkspaceFolders_NenhumaPastaCom0", query) : Loc.Get("EntriesWorkspaceFolders_AindaNaoTensPastas");

    private bool _lastRenameSucceeded;

    /// <summary>Muda o nome da pasta da linha, depois de o perguntar num diálogo.</summary>
    public AsyncRelayCommand RenameFolderCommand { get; private set; } = null!;

    /// <summary>Levantado depois de as entradas mudarem e antes de as listas recarregarem, com o nome antigo e o novo.</summary>
    internal event Action<string, string>? FolderRenamed;

    /// <summary>
    /// Pergunta o nome novo e muda-o em todas as entradas da pasta. O caminho é o de sempre
    /// (<see cref="RenameCategoryCommand"/>, que volta a validar); só a pergunta passou a ser um diálogo.
    /// </summary>
    public async Task<bool> RenameFolderAsync(string? name, int entryCount)
    {
        if (!IsUnlocked || IsBusy || string.IsNullOrWhiteSpace(name) || (name == Loc.Get("EntriesWorkspace_Todas") || name == Loc.Get("EntriesWorkspace_SemPasta"))) return false;
        var target = await _dialogs.AskFolderNameAsync(name, entryCount);
        if (target is null || !IsUnlocked) return false;
        RenameSource = name;
        RenameTarget = target;
        // Pelo comando, e não pelo método: o «A mudar…» da página segue o IsBusyVisible dele, que só
        // aparece se a mudança demorar e desaparece quando acaba, com sucesso ou erro.
        _lastRenameSucceeded = false;
        await RenameCategoryCommand.ExecuteAsync();
        var renamed = _lastRenameSucceeded;
        if (!renamed) { RenameSource = null; RenameTarget = ""; }
        return renamed;
    }

    private static bool IsFolder(CategorySummary category) => (category.Name != Loc.Get("EntriesWorkspace_Todas") && category.Name != Loc.Get("EntriesWorkspace_SemPasta"));

    private void RefreshFolderRows()
    {
        foreach (var name in new[] { nameof(FolderRows), nameof(FolderCount), nameof(HasFolderRows), nameof(ShowFolderLoading), nameof(HasNoFolderRows), nameof(HasNoFolderResults), nameof(NoFolderRowsTitle) })
            Changed(name);
    }

    private void InitializeFolderPresentation()
    {
        RenameFolderCommand = new AsyncRelayCommand(async parameter =>
        {
            if (parameter is FolderRowItem { CanRename: true } row) await RenameFolderAsync(row.Name, row.Count);
        });
        CategorySummaries.CollectionChanged += (_, _) => { if (!_updatingCategories) RefreshFolderRows(); };
    }
}
