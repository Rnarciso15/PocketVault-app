// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Input;
using PocketVault.App.Presentation;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Documents;
using PocketVault.Application.Import;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;
namespace PocketVault.App;

public sealed partial class ShellViewModel
{
    public string Section => _navigation.Current;

    public string SectionTitle => Section switch
    {
        "Entradas" or "Acesso rápido" or "Favoritos" => Loc.Get("Nav_QuickAccess"),
        "Categorias" => Loc.Get("Nav_Folders"),
        "Gerador" => Loc.Get("Nav_CreatePassword"),
        "Backups" => Loc.Get("Nav_Backups"),
        "Importar" => Loc.Get("Nav_ImportPasswords"),
        "Segurança" => Loc.Get("Nav_Security"),
        "Atalhos" => Loc.Get("Nav_Shortcuts"),
        "Notas" => Loc.Get("Nav_Notes"),
        "Documentos" => Loc.Get("Nav_Documents"),
        "Sobre" => Loc.Get("Nav_About"),
        "Conta" => Loc.Get("Nav_Account"),
        _ => Section
    };

    public string SectionSubtitle => Section switch
    {
        "Entradas" or "Acesso rápido" => Loc.Get("NavSub_Entries"),
        "Favoritos" => Loc.Get("NavSub_Favorites"),
        "Categorias" => Loc.Get("NavSub_Folders"),
        "Gerador" => Loc.Get("NavSub_Generator"),
        "Backups" => Loc.Get("NavSub_Backups"),
        "Importar" => Loc.Get("NavSub_Import"),
        "Segurança" => Loc.Get("NavSub_Security"),
        "Atalhos" => Loc.Get("NavSub_Shortcuts"),
        "Notas" => Loc.Get("NavSub_Notes"),
        "Documentos" => Loc.Get("NavSub_Documents"),
        _ => Loc.Get("NavSub_Default")
    };

    public bool ShowFavoritesPage => IsUnlocked && Section is "Favoritos" or "Entradas" or "Acesso rápido";

    public bool ShowShellHeader => IsUnlocked && !IsRedesignedPage;

    private bool IsRedesignedPage => ShowFavoritesPage || ShowCategoriesPage || ShowGeneratorPage || ShowNotesPage || ShowDocumentsPage || ShowBackupPage || ShowImportPage || ShowSettingsPage || ShowAccountPage;

    public bool ShowCategoriesPage => IsUnlocked && Section == "Categorias";

    public bool ShowGeneratorPage => IsUnlocked && Section == "Gerador";

    public bool ShowBackupPage => IsUnlocked && Section == "Backups";

    public bool ShowImportPage => IsUnlocked && Section == "Importar";

    public bool ShowSecurityPage => IsUnlocked && Section == "Segurança";

    public bool ShowShortcutsPage => IsUnlocked && Section == "Atalhos";

    public bool ShowSettingsPage => IsUnlocked && Section is "Atalhos" or "Segurança" or "Sobre";

    public bool ShowAccountPage => IsUnlocked && Section == "Conta";

    public bool ShowAboutPage => IsUnlocked && Section == "Sobre";

    public AppVersion Version { get; }

    public bool ShowNotesPage => IsUnlocked && Section == "Notas";

    public bool ShowDocumentsPage => IsUnlocked && Section == "Documentos";

    /// <summary>
    /// The keyboard shortcuts, straight from the catalog the window dispatches from. No copy
    /// is kept here: a second list is a list that drifts.
    /// </summary>
    public IReadOnlyList<ApplicationShortcut> Shortcuts => ShortcutCatalog.All;

    public bool FavoritesSelected => Section is "Favoritos" or "Entradas" or "Acesso rápido";

    public bool EntriesSelected => Section is "Entradas" or "Acesso rápido" && !Favorites.HasCategoryFilter;

    public bool FavoritesOnlySelected => Section == "Favoritos" && !Favorites.HasCategoryFilter;

    public bool SettingsSelected => Section is "Atalhos" or "Sobre" or "Conta";

    public bool CategoriesSelected => Section == "Categorias" || (ShowFavoritesPage && Favorites.HasCategoryFilter);

    public bool GeneratorSelected => Section == "Gerador";

    public bool BackupsSelected => Section == "Backups";

    public bool ImportSelected => Section == "Importar";

    public bool SecuritySelected => Section == "Segurança";

    public bool ShortcutsSelected => Section == "Atalhos";

    public bool NotesSelected => Section == "Notas";

    public bool DocumentsSelected => Section == "Documentos";
}
