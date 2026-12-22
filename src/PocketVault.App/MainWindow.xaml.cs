// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Data;
using System.Windows.Input;
using Wpf.Ui.Controls;
using PocketVault.App.Presentation;

// WinForms também define estes nomes; os apelidos escolhem o WPF uma vez.
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using PocketVault.App.Localization;

namespace PocketVault.App;

/// <summary>Only adapts WPF password controls and the editor layer to the view-model boundary.</summary>
public partial class MainWindow : FluentWindow
{
    private EntriesWorkspaceViewModel? _workspace;
    private bool _resolving;
    private WeakReference<object>? _statusDataContext;
    private bool _hasStatusDataContext;
    private bool _statusDataContextIsNull;

    public MainWindow()
    {
        InitializeComponent();
        _navIndicator = new NavIndicator(Sidebar, NavIndicatorBar);
        Loaded += (_, _) => _navIndicator.Update(animate: false);
        RecoveryKitSetupLayer.IsVisibleChanged += (_, _) => PlaceToast();
        RecoveryKitSetupLayer.SizeChanged += (_, _) => PlaceToast();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ShellViewModel old) { Detach(old.Workspace); old.PropertyChanged -= OnShellPropertyChanged; old.Toasts.PropertyChanged -= OnToastsChanged; old.Notes.PropertyChanged -= OnNotesFocusModeChanged; old.OnboardingRequested -= OnOnboardingRequested; }
            if (e.NewValue is ShellViewModel current)
            {
                Attach(current.Workspace);
                current.PropertyChanged += OnShellPropertyChanged;
                current.Toasts.PropertyChanged += OnToastsChanged;
                current.Notes.PropertyChanged += OnNotesFocusModeChanged;
                current.OnboardingRequested += OnOnboardingRequested;
                _wasUnlocked = current.IsUnlocked;
                _lastSection = current.IsUnlocked ? current.Section : null;
            }
        };
        PreviewKeyDown += OnActivityInput;
        PreviewKeyDown += OnPreviewKeyDown;
        MouseMove += OnActivityInput;
        PreviewMouseDown += OnActivityInput;
        PreviewTouchDown += OnActivityInput;
        PreviewStylusDown += OnActivityInput;
        // Sem abertura de marca: o ecrã bloqueado aparece em 160 ms por cima do arranque.
        Loaded += (_, _) => { if (LockedLayer.IsVisible) Transitions.Enter(LockedLayer, Transitions.LayerMs, shiftY: 0); };
        Presentation.ScreenCaptureProtection.Attach(this);
        WindowLayout.Apply(this, Width, Height);
        SizeChanged += (_, e) => WindowLayout.Apply(this, e.NewSize.Width, e.NewSize.Height);
    }


    private NavIndicator? _navIndicator;
    private bool _navIndicatorPending;

    /// <summary>Os botões do menu lateral, de cima para baixo (o botão de bloquear não conta).</summary>
    private IEnumerable<FrameworkElement> NavItems()
    {
        var style = TryFindResource("Pv.NavItem");
        var found = new List<System.Windows.Controls.Button>();
        void Walk(DependencyObject node)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            {
                if (child is System.Windows.Controls.Button button && ReferenceEquals(button.Style, style)) found.Add(button);
                else Walk(child);
            }
        }
        Walk(Sidebar);
        // Ordem do menu (o grupo de baixo está declarado antes no XAML, mas aparece depois): a mesma lista que decide o sentido do deslize.
        return found.OrderBy(button => MotionPolicy.NavigationOrder.ToList().IndexOf(button.CommandParameter as string ?? ""));
    }

    /// <summary>A barra do menu segue o item selecionado: agendada uma vez por rajada de notificações, depois de o layout assentar.</summary>
    private void ScheduleNavIndicator()
    {
        if (_navIndicatorPending || _navIndicator is null) return;
        _navIndicatorPending = true;
        Dispatcher.BeginInvoke(new Action(() => { _navIndicatorPending = false; _navIndicator?.Update(animate: true); }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private bool _wasUnlocked;
    private Views.OnboardingWindow? _onboardingWindow;
    private string? _lastSection;

    private void OnOnboardingRequested(object? sender, EventArgs e)
    {
        if (sender is not ShellViewModel { Onboarding: { } onboarding }) return;
        // Abre depois de a janela principal terminar o desbloqueio. Não é modal: as ações do tutorial (Segurança, Cópias de
        // segurança) abrem páginas desta janela e o tutorial continua aberto por cima. Não toca no cofre.
        Dispatcher.BeginInvoke(() =>
        {
            if (_onboardingWindow is { IsLoaded: true } open) { open.Activate(); return; }
            _onboardingWindow = new Views.OnboardingWindow(onboarding) { Owner = this };
            _onboardingWindow.Closed += (_, _) => _onboardingWindow = null;
            _onboardingWindow.Show();
        });
    }

    private void OnNotesFocusModeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NotesViewModel.IsFocusMode)) UpdateFocusMode();
    }

    private void UpdateFocusMode()
    {
        if (DataContext is not ShellViewModel shell || ContentLayer.ColumnDefinitions.Count < 2 || ContentLayer.Children.Count == 0) return;
        var hide = shell.ShowNotesPage && shell.Notes.IsFocusMode;
        ContentLayer.ColumnDefinitions[0].Width = new GridLength(hide ? 0 : 200);
        ContentLayer.Children[0].Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnShellPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.ShowNotesPage) or null) UpdateFocusMode();
        if (e.PropertyName is null || e.PropertyName.EndsWith("Selected", StringComparison.Ordinal) || e.PropertyName == nameof(ShellViewModel.Section)) ScheduleNavIndicator();
        if (sender is not ShellViewModel shell) return;
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.IsUnlocked):
                OnUnlockedChanged(shell.IsUnlocked);
                break;
            // A secção é notificada em muitas atualizações; só uma mudança real de página anima.
            case nameof(ShellViewModel.Section) when shell.IsUnlocked && shell.Section != _lastSection:
                // Deslize lateral para o lado do sentido da navegação (a página antiga já saiu: nada atrasa o uso).
                if (_lastSection is not null) Choreography.SlideIn(PageHost, MotionPolicy.SlideDirection(_lastSection, shell.Section));
                _lastSection = shell.Section;
                break;
        }
    }

    private void RecoveryKitReminderDismiss_Click(object sender, RoutedEventArgs e) => (DataContext as ShellViewModel)?.RecoveryKit.DismissReminder();

    private void OnStatusLiveRegionTargetUpdated(object sender, DataTransferEventArgs e)
    {
        if (!ReferenceEquals(e.TargetObject, StatusLiveRegion) ||
            e.Property != System.Windows.Controls.TextBlock.TextProperty) return;

        var statusDataContext = StatusLiveRegion.GetBindingExpression(
            System.Windows.Controls.TextBlock.TextProperty)?.DataItem;
        // A primeira transferência só estabelece o estado inicial deste contexto.
        if (!_hasStatusDataContext || !IsSameStatusDataContext(statusDataContext))
        {
            _hasStatusDataContext = true;
            _statusDataContextIsNull = statusDataContext is null;
            _statusDataContext = statusDataContext is null ? null : new WeakReference<object>(statusDataContext);
            return;
        }

        var status = StatusLiveRegion.Text;
        if (string.IsNullOrWhiteSpace(status))
        {
            return;
        }

        if (!StatusLiveRegion.IsLoaded) return;

        RaiseStatusLiveRegionChanged();
    }

    private bool IsSameStatusDataContext(object? current)
    {
        if (current is null) return _statusDataContextIsNull;
        return !_statusDataContextIsNull && _statusDataContext is not null &&
            _statusDataContext.TryGetTarget(out var previous) && ReferenceEquals(current, previous);
    }

    private void RaiseStatusLiveRegionChanged()
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(StatusLiveRegion);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnToastsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToastPresenter.Current) && sender is ToastPresenter { Current: not null })
        {
            PlaceToast();
            // Entra do canto inferior direito: sobe 16 px com fade (o texto de estado é o que já existia).
            Choreography.ToastIn(ToastHost);
            // Sucesso: o visto desenha-se junto ao texto; um aviso mantém o ícone parado. Sem movimento aparece já desenhado.
            if (sender is ToastPresenter { Current.IsWarning: false }) Choreography.DrawCheck(ToastIcon);
        }
    }

    /// <summary>
    /// Com o passo obrigatório do kit aberto (uma modal sobre o cofre), o aviso breve fica logo por baixo do cartão da modal e
    /// alinhado com ele, em vez de largado no canto do ecrã. Sem modal, volta à posição normal.
    /// </summary>
    private void PlaceToast()
    {
        var card = RecoveryKitSetupLayer.FindName("KitCard") as FrameworkElement;
        if (RecoveryKitSetupLayer.IsVisible && card is { IsLoaded: true, ActualHeight: > 0 } && ToastHost.Parent is UIElement parent)
        {
            var bottom = card.TransformToAncestor(parent).Transform(new System.Windows.Point(0, card.ActualHeight)).Y;
            ToastHost.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            ToastHost.VerticalAlignment = VerticalAlignment.Top;
            ToastHost.Margin = new Thickness(24, bottom + 12, 24, 0);
            ToastHost.MaxWidth = Math.Max(240, card.ActualWidth);
        }
        else
        {
            ToastHost.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
            ToastHost.VerticalAlignment = VerticalAlignment.Bottom;
            ToastHost.Margin = new Thickness(224, 0, 24, 24);
            ToastHost.MaxWidth = 560;
        }
    }

    /// <summary>
    /// A camada que fica à frente entra; a que sai desaparece logo. Chamado da mudança de estado do
    /// shell e nunca esperado: ao bloquear, a chave já foi revogada antes de este código correr.
    /// </summary>
    private void OnUnlockedChanged(bool unlocked)
    {
        if (unlocked == _wasUnlocked) return;
        _wasUnlocked = unlocked;
        if (unlocked)
        {
            Transitions.Enter(ContentLayer, Transitions.LayerMs, shiftY: 0);
            // O cofre revela-se em cascata: os itens do menu entram um a um (20 ms entre eles, no máximo dez).
            var navIndex = 0;
            foreach (var item in NavItems()) Choreography.CascadeIn(item, navIndex++);
            Dispatcher.BeginInvoke(new Action(() => _navIndicator?.Update(animate: false)), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        else { _lastSection = null; Transitions.Enter(LockedLayer, Transitions.LockMs, shiftY: 0); (DataContext as ShellViewModel)?.Onboarding?.DismissForLock(); }
    }

    private void Attach(EntriesWorkspaceViewModel workspace)
    {
        _workspace = workspace;
        workspace.EditorCompleted += CloseEditorWithMotion;
        workspace.Locked += CloseEditor;
    }

    private void Detach(EntriesWorkspaceViewModel workspace)
    {
        workspace.EditorCompleted -= CloseEditorWithMotion;
        workspace.Locked -= CloseEditor;
        if (ReferenceEquals(_workspace, workspace)) _workspace = null;
    }

    /// <summary>Guardar e descartar terminam o editor pelo mesmo evento que a janela usava para fechar; aqui é só deixar de o mostrar.</summary>
    private void CloseEditor(object? sender, EventArgs e) => _workspace?.CloseEditor();

    private bool _editorClosing;

    /// <summary>
    /// Guardar ou descartar fecha o editor a descer (160 ms). Bloquear continua a fechar de imediato (<see cref="CloseEditor"/>): com o
    /// cofre bloqueado nenhum campo pode ficar à vista nem mais um instante.
    /// </summary>
    private void CloseEditorWithMotion(object? sender, EventArgs e)
    {
        if (_workspace is null || !_workspace.ShowEditor || _editorClosing) { _workspace?.CloseEditor(); return; }
        _editorClosing = true;
        var workspace = _workspace;
        Choreography.SheetOut(EditorLayer, EditorDialog, () =>
        {
            _editorClosing = false;
            workspace.CloseEditor();
        });
    }

    private void RecoveryKitSetupLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        Choreography.SheetIn(RecoveryKitSetupLayer, RecoveryKitSetupLayer.FindName("KitCard") as FrameworkElement);
    }

    private void EditorLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || _workspace is null) return;
        // O que o Loaded da janela fazia. E o foco tem de entrar na camada: sem isto o
        // teclado fica no que está por baixo, que o utilizador já não consegue ver.
        if (!string.IsNullOrEmpty(_workspace.Draft.Password)) _workspace.PresentDraftPassword();
        Choreography.SheetIn(EditorLayer, EditorDialog);
        Dispatcher.BeginInvoke(new Action(() => { if (!EditorView.FocusFirstField()) EditorLayer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }));
    }

    private void EditorClose_Click(object sender, RoutedEventArgs e) => RequestEditorClose();

    private void PaletteScrim_MouseDown(object sender, MouseButtonEventArgs e) { if (DataContext is ShellViewModel shell) shell.Palette.Close(); }
    private void PalettePanel_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private async void PaletteList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ShellViewModel shell && shell.Palette.IsOpen && PaletteList.SelectedItem is not null) await shell.Palette.RunSelectedAsync();
    }

    private async void PaletteInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ShellViewModel shell || !shell.Palette.IsOpen) return;
        switch (e.Key)
        {
            case Key.Down: shell.Palette.Move(1); e.Handled = true; break;
            case Key.Up: shell.Palette.Move(-1); e.Handled = true; break;
            case Key.Enter:
                e.Handled = true;
                try { await shell.Palette.RunSelectedAsync(); }
                catch (OperationCanceledException) { }
                catch { shell.SetStatus(Loc.Get("Main_NaoFoiPossivelExecutarO")); }
                break;
        }
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || !IsShortcut(e.Key, Keyboard.Modifiers)) return;
        // Nas notas, Ctrl+K é «Ligação» e Ctrl+Enter marca a tarefa (a página trata-os); «Saltar para a pesquisa» fica para as outras páginas.
        if (e.Key is Key.K or Key.F or Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && IsInsideNotes(e.OriginalSource as DependencyObject)) return;
        // Nas notas, Ctrl+S guarda (KeyBinding da página) e o gerador, a nota nova e o documento novo ficam à página: o editor Markdown é dono do teclado.
        if (e.Key is Key.S or Key.G or Key.A or Key.N && (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            && IsInsideNotes(e.OriginalSource as DependencyObject) && !(e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)) return;
        // Nunca se interceta um atalho de criação/navegação com o foco num campo de texto, numa password ou no editor Markdown.
        if (IsNavigationShortcut(e.Key, Keyboard.Modifiers) && IsTextEntry(e.OriginalSource as DependencyObject)) return;
        // Nas notas, Ctrl+F é «Procurar na nota» e o Esc fecha primeiro a procura, o diálogo da ligação ou o mapa de atalhos.
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && NotesViewOf(e.OriginalSource as DependencyObject) is { WantsEscape: true }) return;
        // Consume repeats too: holding Ctrl+N must never replace a new draft repeatedly.
        e.Handled = true;
        if (e.IsRepeat) return;
        try { await ExecuteShortcutAsync(e.Key, Keyboard.Modifiers, e.OriginalSource as FrameworkElement); }
        catch (OperationCanceledException) { }
        catch { if (DataContext is ShellViewModel shell) shell.SetStatus(Loc.Get("Main_NaoFoiPossivelExecutarO2")); }
    }

    /// <summary>Os atalhos que abrem outra página (gerador, nota nova, documento novo) e por isso não podem roubar teclas a quem escreve.</summary>
    public static bool IsNavigationShortcut(Key key, ModifierKeys modifiers) =>
        (key == Key.G && modifiers == ModifierKeys.Control)
        || (key is Key.N or Key.A && modifiers == (ModifierKeys.Control | ModifierKeys.Shift));

    private static bool IsTextEntry(DependencyObject? source)
    {
        for (var current = source; current is not null;
             current = current is ContentElement element ? System.Windows.LogicalTreeHelper.GetParent(element) : System.Windows.Media.VisualTreeHelper.GetParent(current))
            if (current is System.Windows.Controls.Primitives.TextBoxBase or System.Windows.Controls.PasswordBox
                or System.Windows.Controls.ComboBox { IsEditable: true }) return true;
        return false;
    }

    private static bool IsInsideNotes(DependencyObject? source) => NotesViewOf(source) is not null;

    private static Views.NotesView? NotesViewOf(DependencyObject? source)
    {
        for (var current = source; current is not null;
             current = current is ContentElement element ? System.Windows.LogicalTreeHelper.GetParent(element) : System.Windows.Media.VisualTreeHelper.GetParent(current))
            if (current is Views.NotesView view) return view;
        return null;
    }

    private async void OnActivityInput(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ShellViewModel shell) await shell.OnActivityAsync();
    }

    /// <summary>Lê o <see cref="ShortcutCatalog"/> em vez de repetir a lista, para a página e a janela não discordarem.</summary>
    public static bool IsShortcut(Key key, ModifierKeys modifiers) => ShortcutCatalog.Matches(key, modifiers);

    public async Task ExecuteShortcutAsync(Key key, ModifierKeys modifiers, FrameworkElement? origin = null)
    {
        if (!IsEnabled || !IsShortcut(key, modifiers) || DataContext is not ShellViewModel shell) return;
        if (key == Key.L)
        {
            await shell.LockAsync();
            return;
        }
        // O passo obrigatório do kit cobre tudo o resto: nenhum atalho abre, cria ou guarda por baixo dele.
        if (shell.ShowRecoveryKitSetup) return;
        if (key == Key.Escape)
        {
            if (shell.Palette.IsOpen) { shell.Palette.Close(); return; }
            // Escape closes a dropdown before it closes the surrounding editor.
            for (DependencyObject? current = origin; current is not null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
                if (current is System.Windows.Controls.ComboBox { IsDropDownOpen: true } combo) { combo.IsDropDownOpen = false; return; }
            if (shell.IsAwaitingSecondFactor) { await shell.CancelSecondFactorCommand.ExecuteAsync(); return; }
            // Depois do editor, o detalhe: Esc fecha o que está mais à frente, uma coisa de cada vez.
            if (shell.Workspace.ShowEditor) { await CloseEditorAsync(); return; }
            // Esc também cancela a edição dos detalhes de um documento: o KeyBinding da página nunca corre,
            // porque este PreviewKeyDown já marcou o Esc como tratado.
            if (shell.ShowDocumentsPage && shell.Documents.IsEditingMetadata && shell.Documents.CancelMetadataCommand.CanExecute(null))
            { await shell.Documents.CancelMetadataCommand.ExecuteAsync(); return; }
            if (shell.IsUnlocked && shell.ShowFavoritesPage && shell.Favorites.HasSelection) shell.Favorites.CloseDetail();
            return;
        }
        await shell.EvaluateAutoLockAsync();
        if (!shell.IsUnlocked || _resolving || shell.Workspace.IsBusy) return;
        switch (key)
        {
            case Key.K when !shell.Workspace.ShowEditor && !shell.IsAwaitingSecondFactor:
                shell.Palette.Open();
                PaletteInput.Dispatcher.BeginInvoke(new Action(() => PaletteInput.Focus()), System.Windows.Threading.DispatcherPriority.Input);
                break;
            case Key.F when !shell.Workspace.ShowEditor:
                if (shell.ShowFavoritesPage) FavoritesPage.FocusSearch();
                else if (shell.ShowCategoriesPage) FoldersPage.FocusSearch();
                break;
            case Key.N when modifiers == ModifierKeys.Control:
                await shell.Workspace.NewEntryCommand.ExecuteAsync();
                break;
            case Key.S when !shell.Workspace.ShowEditor && shell.ShowDocumentsPage && shell.Documents.IsEditingMetadata:
                if (shell.Documents.SaveMetadataCommand.CanExecute(null)) await shell.Documents.SaveMetadataCommand.ExecuteAsync();
                break;
            case Key.S when shell.Workspace.ShowEditor:
                await shell.Workspace.SaveEntryCommand.ExecuteAsync();
                break;
            case Key.S when shell.ShowNotesPage:
                if (shell.Notes.SaveCommand.CanExecute(null)) await shell.Notes.SaveCommand.ExecuteAsync();
                break;
            // Os três que se seguem não valem com o editor de passwords aberto (é um modal): não se salta de página por cima dele.
            case Key.G when !shell.Workspace.ShowEditor && !shell.IsAwaitingSecondFactor:
                await shell.NavigateAsync("Gerador");
                break;
            case Key.N when !shell.Workspace.ShowEditor && modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                await shell.NavigateAsync("Notas");
                if (shell.ShowNotesPage && shell.Notes.NewCommand.CanExecute(null)) await shell.Notes.NewCommand.ExecuteAsync();
                break;
            case Key.A when !shell.Workspace.ShowEditor:
                await shell.NavigateAsync("Documentos");
                if (shell.ShowDocumentsPage && shell.Documents.ImportCommand.CanExecute(null)) await shell.Documents.ImportCommand.ExecuteAsync();
                break;
            case Key.Enter when shell.Workspace.ShowEditor:
                await shell.Workspace.SaveEntryCommand.ExecuteAsync();
                break;
            case Key.C when shell.Workspace.ShowEditor && shell.Workspace.HasSelectedEntry:
                await shell.Workspace.CopySelectedPasswordCommand.ExecuteAsync();
                break;
            case Key.C when !shell.Workspace.ShowEditor && shell.ShowFavoritesPage && origin?.DataContext is FavoriteCardItem card:
                await shell.Favorites.CopyPasswordCommand.ExecuteAsync(card);
                break;
            case Key.C when !shell.Workspace.ShowEditor && shell.ShowFavoritesPage && shell.Favorites.HasSelection:
                await shell.Favorites.CopyDetailPasswordCommand.ExecuteAsync();
                break;
        }
    }

    /// <summary>Um rascunho por gravar é resolvido com o utilizador antes de o editor desaparecer (o caminho do antigo <c>Closing</c>).</summary>
    private async void RequestEditorClose() => await CloseEditorAsync();

    private async Task CloseEditorAsync()
    {
        if (_workspace is null || !_workspace.ShowEditor) return;
        _ = await ResolveEntryDraftForUpdateAsync();
    }

    public async Task<bool> ResolveEntryDraftForUpdateAsync()
    {
        if (_workspace is null || !_workspace.ShowEditor) return true;
        if (_resolving || _workspace.IsBusy) return false;
        _resolving = true;
        try
        {
            if (!await _workspace.ResolveDraftAsync()) return false;
            _workspace.CloseEditor();
            return true;
        }
        finally { _resolving = false; }
    }
}
