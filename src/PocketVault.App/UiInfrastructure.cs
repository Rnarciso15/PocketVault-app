// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using PocketVault.App.Localization;

namespace PocketVault.App;

public interface IExternalUriLauncher { void Open(Uri uri); }
public sealed class WindowsExternalUriLauncher : IExternalUriLauncher
{
    public void Open(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }
}

/// <summary>Fronteira do sistema operativo para escolher um ficheiro a importar (um diálogo do SO, que nenhum teste consegue conduzir). O caminho devolvido é efémero e nunca persiste.</summary>
public interface ICsvFilePicker { string? PickCsvToImport(); }

/// <summary>Escolher onde guardar o CSV exportado (diálogo do SO). O caminho é efémero e nunca persiste.</summary>
public interface ICsvExportPicker { string? PickCsvToSave(); }

public sealed class WindowsCsvExportPicker : ICsvExportPicker
{
    public string? PickCsvToSave()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.Get("UiInfrastructure_GuardarAsPalavrasPasseExportadas"),
            Filter = Loc.Get("UiInfrastructure_FicheirosCSVCsvCsv"),
            FileName = "pocketvault-passwords.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

public sealed class WindowsCsvFilePicker : ICsvFilePicker
{
    public string? PickCsvToImport()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("UiInfrastructure_EscolherFicheiroCSVParaImportar"),
            Filter = Loc.Get("UiInfrastructure_FicheirosCSVCsvCsvTodos"),
            CheckFileExists = true,
            Multiselect = false,
            DereferenceLinks = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

/// <summary>
/// Mantém um diálogo dentro do monitor onde abre. <c>CenterOwner</c> não chega: um diálogo de tamanho fixo ou com
/// <c>SizeToContent</c> pode ficar com os botões fora do ecrã. Corre depois de a janela ter handle e tamanho
/// renderizado, e usa a área de trabalho do monitor onde ela realmente ficou.
/// </summary>
public static class DialogPlacement
{
    public static void KeepOnScreen(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.SourceInitialized += (_, _) => Clamp(window);
        window.ContentRendered += (_, _) => Clamp(window);
    }

    private static void Clamp(Window window)
    {
        var source = PresentationSource.FromVisual(window);
        if (source?.CompositionTarget is null) return;

        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var work = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;

        var toDevice = source.CompositionTarget.TransformFromDevice;
        var topLeft = toDevice.Transform(new System.Windows.Point(work.Left, work.Top));
        var bottomRight = toDevice.Transform(new System.Windows.Point(work.Right, work.Bottom));
        var availableWidth = bottomRight.X - topLeft.X;
        var availableHeight = bottomRight.Y - topLeft.Y;
        if (availableWidth <= 0 || availableHeight <= 0) return;

        window.MaxWidth = availableWidth;
        window.MaxHeight = availableHeight;
        if (!double.IsNaN(window.Width) && window.Width > availableWidth) window.Width = availableWidth;
        if (!double.IsNaN(window.Height) && window.Height > availableHeight) window.Height = availableHeight;

        var width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        var height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        if (!double.IsNaN(width)) window.Left = Math.Clamp(window.Left, topLeft.X, Math.Max(topLeft.X, bottomRight.X - width));
        if (!double.IsNaN(height)) window.Top = Math.Clamp(window.Top, topLeft.Y, Math.Max(topLeft.Y, bottomRight.Y - height));
    }
}

public interface INavigationService { string Current { get; } void Navigate(string page); }

public sealed class NavigationService : INavigationService, INotifyPropertyChanged
{
    private string _current = "Acesso rápido";
    public string Current => _current;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Navigate(string page)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(page);
        if (string.Equals(_current, page, StringComparison.Ordinal)) return;
        _current = page;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
    }
}

/// <summary>Drafts are process-local and discarded by every lock transition.</summary>
public interface IEntryDraftStore { EntryDraft Draft { get; } bool IsDirty { get; } void MarkClean(); void Discard(); }
public sealed class EntryDraftStore : IEntryDraftStore
{
    public EntryDraft Draft { get; } = new();
    public bool IsDirty => Draft.IsDirty;
    public void MarkClean() => Draft.MarkClean();
    public void Discard() => Draft.Clear();
}

public sealed class EntryDraft : INotifyPropertyChanged
{
    private string _name = "", _username = "", _url = "", _notes = "", _category = "", _tags = "", _password = "";
    private bool _isFavorite, _isDirty;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Username { get => _username; set => Set(ref _username, value); }
    public string Url { get => _url; set => Set(ref _url, value); }
    public string Notes { get => _notes; set => Set(ref _notes, value); }
    public string Category { get => _category; set => Set(ref _category, value); }
    public string Tags { get => _tags; set => Set(ref _tags, value); }
    public bool IsFavorite { get => _isFavorite; set => Set(ref _isFavorite, value); }
    /// <summary>Process-local editor secret; clear it on save, discard and lock.</summary>
    public string Password { get => _password; set => Set(ref _password, value); }
    public bool IsDirty { get => _isDirty; private set { _isDirty = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDirty))); } }
    public void Load(PocketVault.Core.Vaults.LoginEntry entry)
    {
        _name = entry.Name; _username = entry.Username; _url = entry.Url; _notes = entry.Notes; _category = entry.Category ?? ""; _tags = string.Join(", ", entry.Tags); _password = ""; _isFavorite = entry.IsFavorite; _isDirty = false;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
    public void Clear() { _name = _username = _url = _notes = _category = _tags = _password = ""; _isFavorite = _isDirty = false; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); }
    public void MarkClean() => IsDirty = false;
    private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null) { if (EqualityComparer<T>.Default.Equals(field, value)) return; field = value; IsDirty = true; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
}

public enum DraftDecision { Save, Discard, Cancel }

/// <summary>As três saídas do aviso de abrir fora.</summary>
public enum OpenOutsideDecision { Cancel, Export, Open }
public interface IUiDialogService
{
    Task<bool> ConfirmAsync(string message, string? title = null, string? confirmLabel = null);
    Task<DraftDecision> ResolveDraftAsync(string title = "PocketVault");
    Task InformAsync(string message, string title = "PocketVault");

    /// <summary>Mostra o que falta e pergunta; true só se a resposta for o restauro parcial (quem chama ainda pede confirmação própria).</summary>
    Task<bool> AskAboutMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing);

    /// <summary>A mesma lista, só para ler. Não tem forma de fazer o aviso desaparecer.</summary>
    Task ShowMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing, Guid backupId, DateTimeOffset restoredUtc);

    /// <summary>Pede a Master Password para uma operação concreta (null se cancelar). Pedida onde é usada, nunca guardada desde o desbloqueio.</summary>
    Task<string?> RequestMasterPasswordAsync(string reason);

    /// <summary>O aviso do texto em claro que sai do cofre. Três respostas, e sem atalho para nenhuma.</summary>
    Task<OpenOutsideDecision> AskAboutOpeningOutsideAsync(string fileName);

    /// <summary>
    /// O nome novo de uma pasta, ou null se a resposta for cancelar. Diz quantas entradas mudam.
    /// </summary>
    Task<string?> AskFolderNameAsync(string currentName, int entryCount);
}
public sealed class WpfUiDialogService : IUiDialogService
{
    public Task<bool> ConfirmAsync(string message, string? title = null, string? confirmLabel = null)
    {
        title ??= Loc.Get("UiInfrastructure_TensACerteza");
        confirmLabel ??= Loc.Get("Import_Continuar");
        var dialog = new Views.ConfirmDialog(message, title, confirmLabel) { Owner = System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive) ?? System.Windows.Application.Current.MainWindow };
        dialog.ShowDialog();
        return Task.FromResult(dialog.Confirmed);
    }
    public Task<DraftDecision> ResolveDraftAsync(string title = "PocketVault")
    {
        var dialog = new Views.DraftDecisionDialog { Owner = System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive) ?? System.Windows.Application.Current.MainWindow };
        dialog.ShowDialog();
        return Task.FromResult(dialog.Decision);
    }
    public Task InformAsync(string message, string title = "PocketVault") { System.Windows.MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information); return Task.CompletedTask; }

    public Task<bool> AskAboutMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing)
    {
        var dialog = Views.MissingDocumentsDialog.ToDecide(missing);
        dialog.Owner = Owner();
        dialog.ShowDialog();
        return Task.FromResult(dialog.WantsPartial);
    }

    public Task ShowMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing, Guid backupId, DateTimeOffset restoredUtc)
    {
        var dialog = Views.MissingDocumentsDialog.ToRead(missing, backupId, restoredUtc);
        dialog.Owner = Owner();
        dialog.ShowDialog();
        return Task.CompletedTask;
    }

    public Task<OpenOutsideDecision> AskAboutOpeningOutsideAsync(string fileName)
    {
        var dialog = new Views.OpenOutsideDialog(fileName) { Owner = Owner() };
        dialog.ShowDialog();
        return Task.FromResult(dialog.Decision);
    }

    public Task<string?> RequestMasterPasswordAsync(string reason)
    {
        var dialog = new Views.MasterPasswordPrompt(reason) { Owner = Owner() };
        dialog.ShowDialog();
        return Task.FromResult(dialog.Entered);
    }

    public Task<string?> AskFolderNameAsync(string currentName, int entryCount)
    {
        var dialog = new Views.RenameFolderDialog(currentName, entryCount) { Owner = Owner() };
        dialog.ShowDialog();
        return Task.FromResult(dialog.NewName);
    }

    private static Window? Owner() =>
        System.Windows.Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
        ?? System.Windows.Application.Current.MainWindow;
}

/// <summary>Os diálogos do Windows para escolher o que importar e onde exportar. Nunca sugerem `%TEMP%` nem outro sítio: o destino é sempre o escolhido.</summary>
public sealed class WindowsDocumentFilePicker : Presentation.IDocumentFilePicker
{
    public string? PickProfilePhoto()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("DocumentGateway_EscolherFotografiaDePerfil"),
            Filter = Loc.Get("UiInfrastructure_ImagensJPEGOuPNGJpg"),
            CheckFileExists = true,
            Multiselect = false,
            DereferenceLinks = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickToImport(string title)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = Loc.Get("UiInfrastructure_TodosOsFicheiros"),
            CheckFileExists = true,
            Multiselect = false,
            DereferenceLinks = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickExportDestination(string suggestedName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.Get("UiInfrastructure_ExportarDocumentoParaForaDo"),
            FileName = suggestedName,
            Filter = Loc.Get("UiInfrastructure_TodosOsFicheiros"),
            OverwritePrompt = false,
            AddExtension = false
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

/// <summary>
/// Entrega um ficheiro ao Windows para o programa associado o abrir. Com <c>UseShellExecute</c> não se sabe quando o
/// programa acaba, por isso a limpeza não o espera (ver <c>TemporaryOpenStore</c>). A recusa por tipo é do `gateway`.
/// </summary>
public sealed class WindowsExternalFileLauncher : Presentation.IExternalFileLauncher
{
    public void Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
