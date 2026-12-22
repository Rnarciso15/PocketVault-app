// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using Forms = System.Windows.Forms;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using PocketVault.Application.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Infrastructure.Security;
using PocketVault.Infrastructure.Lifecycle;
using PocketVault.App.BrowserIntegration;
using System.IO;
using PocketVault.Application.Accounts;
using PocketVault.App.Presentation;
using PocketVault.Application.Lifecycle;
using PocketVault.Application.Vaults;
using Wpf.Ui.Appearance;
using PocketVault.Infrastructure.Updates;
using PocketVault.App.Localization;

namespace PocketVault.App;

public partial class App : System.Windows.Application
{
    private ShellViewModel? _shell;
    private DispatcherTimer? _autoLockTimer;
#if POCKETVAULT_PORTABLE
    private DispatcherTimer? _volumeTimer;
    private bool _volumeLost;
#endif
    private AccountComposition? _account;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _window;
    private ApplicationOperationCoordinator? _operations;
    private bool _isExiting;
    private SingleInstanceGuard? _instance;
    private BrowserDiagnosticBridge? _diagnosticBridge;
    private SessionSafetyNet? _safetyNet;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Os diálogos abrem como uma folha que sobe de baixo (só o conteúdo; respeita «reduzir movimento» via MotionPolicy).
        PocketVault.App.Presentation.DialogSheetMotion.Register();
        // Idioma antes de qualquer texto visível (também as mensagens do arranque e da atualização): ADR-0107.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
#if POCKETVAULT_PORTABLE
        // Canal Portable (ADR-0104): valida a raiz antes de qualquer outra coisa, inclusive de ler a preferência de idioma (que
        // vive sob essa raiz), e não tem atualizador automático. Sem raiz válida só se mostra o aviso, no idioma do sistema.
        PocketVault.App.Localization.Loc.Initialize(null);
        if (!PortableStartup.Validate()) { Shutdown(); return; }
        PocketVault.App.Localization.Loc.Initialize(CompositionRoot.LanguagePreference());
        if (e.Args.Length > 0 && e.Args[0] == "--apply-update") { Shutdown(); return; }
#else
        PocketVault.App.Localization.Loc.Initialize(CompositionRoot.LanguagePreference());
#endif
        // «Reduzir animações» (opção própria, independente do Windows): lida antes de qualquer janela animar.
        PocketVault.App.Presentation.MotionPolicy.Initialize(CompositionRoot.MotionPreference());
        if (e.Args.Length > 0 && e.Args[0] == "--apply-update")
        {
            var result = await new UpdateInstallerHelper(CompositionRoot.CreateUpdateSigningKeyRing(), new WindowsUpdateProcessHost())
                .RunAsync(e.Args, CancellationToken.None);
            if (!result.Installed)
            {
                var message = result.FailureReason == UpdateInstallFailureReason.ParentDidNotExit
                    ? Loc.Get("App_OPocketVaultDemorouDemasiadoA")
                    : Loc.Get("App_NaoFoiPossivelConcluirA");
                System.Windows.MessageBox.Show(message, "PocketVault", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }
        if (e.Args.Length > 0 && e.Args[0] == "--package-self-check")
        {
            // Diagnóstico do pacote MSIX: ficheiros sintéticos próprios, nunca o cofre.
            PocketVault.Infrastructure.Windows.PackageSelfCheck.Run();
            Shutdown();
            return;
        }
        // Antes de tudo o resto: se já há uma aplicação aberta neste cofre, o duplo clique
        // quer a janela que existe, não uma segunda sessão a disputar o mesmo SQLite.
        _instance = SingleInstanceGuard.Acquire(AppDataVaultPaths.DatabasePath);
        if (!_instance.IsFirst)
        {
            _instance.SignalExisting();
            _instance.Dispose();
            _instance = null;
            Shutdown();
            return;
        }
        // Pacote MSIX: o cofre vive fora do armazenamento virtualizado (ADR-0102). Uma instalação anterior em
        // %LOCALAPPDATA%\PocketVault é copiada só com consentimento e nunca é alterada nem apagada.
        if (AppDataVaultPaths.IsRelocatedForPackage && !await MigrateLegacyVaultAsync())
        {
            _instance.Dispose();
            _instance = null;
            Shutdown();
            return;
        }
        // Aquece o EF fora da UI (base em memória, sem tocar no cofre); falhar só deixa o arranque a frio.
        _ = Task.Run(async () =>
        {
            try { await SqliteVaultRepository.WarmUpAsync(); }
            catch (Exception) { }
        });
        PocketVault.Infrastructure.Windows.WindowsIntegration.DeclareProcessIdentity();
        ApplicationThemeManager.Apply(ApplicationTheme.Dark);
        ApplicationAccentColorManager.Apply((System.Windows.Media.Color)FindResource("Pv.Accent.Color"), ApplicationTheme.Dark, false, false);
        // O cofre local abre sem conta, sem ativação e sem rede (direção de 2026-12-02, ADR-0062 adenda). A conta só existe para a Cloud:
        // compõe-se aqui para a ligação opcional, nunca como portão de arranque.
        _account = CompositionRoot.ComposeAccount();
        _operations = new ApplicationOperationCoordinator();
        var diagnosticId = Environment.GetEnvironmentVariable("POCKETVAULT_DIAGNOSTIC_EXTENSION_ID");
        if (!string.IsNullOrEmpty(diagnosticId))
        {
            try { _diagnosticBridge = BrowserDiagnosticBridge.Start(39874, [diagnosticId]); }
            catch (Exception ex) when (ex is System.Net.HttpListenerException or ArgumentException or InvalidOperationException) { }
        }
        ShellViewModel? shell = null;
        _shell = shell = new ShellViewModel(CompositionRoot.Compose(_operations, () => shell?.Session,
            () => _window is null ? IntPtr.Zero : new WindowInteropHelper(_window).Handle,
            () => GetResourceStream(new Uri("pack://application:,,,/Assets/PocketVault.MultiSize.ico"))!.Stream,
            ExitApplicationOnDispatcherAsync,
            async () => _window is not null && await _window.ResolveEntryDraftForUpdateAsync(), _account));
        _shell.Notes.UsePreferences(CompositionRoot.NoteEditorPreferences());
        _window = new MainWindow { DataContext = _shell };
#if POCKETVAULT_PORTABLE
        // Canal não oficial até validação (ADR-0104): sinalização clara na janela.
        _window.Title = Loc.Get("App_PocketVaultPortableExperimentalNaoOf");
#endif
        _window.StateChanged += async (_, _) => { if (_window.WindowState == WindowState.Minimized) await _shell.OnMinimizedAsync(); };
        _window.Closing += WindowClosing;
        CreateTrayIcon();
        _window.Show();
#if !POCKETVAULT_PORTABLE
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            UpdateHelperStager.CleanupStaleHelpers();
        });
        _shell.Updates.CheckOnStartup();
#endif
        // Aviso opcional de renovação da ligação à Cloud (só existe com conta ligada); nunca bloqueia o uso local.
        if (_shell.ConnectionRenewal is { } renewal) _ = renewal.RefreshAsync();
        // Só agora, com janela para mostrar. Um pedido chegado durante o arranque não se perde:
        // o evento é de reposição automática e fica sinalizado até alguém o esperar.
        _instance.ListenForOtherInstances(() => Dispatcher.BeginInvoke(new Action(ShowWindow)));
        _safetyNet = new SessionSafetyNet(Dispatcher, _shell.LockAsync,
            message => System.Windows.MessageBox.Show(message, "PocketVault", MessageBoxButton.OK, MessageBoxImage.Warning));
        _safetyNet.Install();
        _autoLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _autoLockTimer.Tick += async (_, _) => await _shell.EvaluateAutoLockAsync();
        _autoLockTimer.Start();
#if POCKETVAULT_PORTABLE
        // Volume desaparecido com a sessão aberta: bloqueia já (a revogação da VEK é síncrona, ADR-0016) e não deixa recriar cofre.
        _volumeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _volumeTimer.Tick += async (_, _) =>
        {
            if (_volumeLost) return;
            var available = await Task.Run(PortableStartup.IsVolumeAvailable).ConfigureAwait(true);
            if (available) return;
            _volumeLost = true;
            await _shell.LockAsync();
            System.Windows.MessageBox.Show(Loc.Get("App_AUnidadeDoCofreFicou"),
                "PocketVault Portable", MessageBoxButton.OK, MessageBoxImage.Warning);
            ExitApplication();
        };
        _volumeTimer.Start();
#endif
        // Só repara o que já foi acordado neste computador; num computador novo não faz nada e
        // deixa a decisão ao convite. Fora do caminho do arranque: mexe no perfil do utilizador.
#if !POCKETVAULT_PORTABLE
        _ = _shell.Windows.RepairIfNeededAsync();
#endif
    }

    /// <returns><c>false</c> quando a aplicação deve fechar sem criar nada (o utilizador não decidiu ou a cópia falhou).</returns>
    private static async Task<bool> MigrateLegacyVaultAsync()
    {
        var result = await PocketVault.Infrastructure.Storage.LegacyDataMigration.RunAsync(
            AppDataVaultPaths.LegacyRoot, AppDataVaultPaths.Root, () =>
            {
                var answer = System.Windows.MessageBox.Show(
                    Loc.Get("App_EncontramosUmCofreDeUma"),
                    "PocketVault", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                return answer switch
                {
                    MessageBoxResult.Yes => PocketVault.Infrastructure.Storage.LegacyMigrationChoice.Copy,
                    MessageBoxResult.No => PocketVault.Infrastructure.Storage.LegacyMigrationChoice.StartEmpty,
                    _ => PocketVault.Infrastructure.Storage.LegacyMigrationChoice.Exit
                };
            }).ConfigureAwait(true);
        if (result.Outcome == PocketVault.Infrastructure.Storage.LegacyMigrationOutcome.Failed)
            System.Windows.MessageBox.Show(
                Loc.Get("App_NaoFoiPossivelCopiarO"),
                "PocketVault", MessageBoxButton.OK, MessageBoxImage.Warning);
        return result.Outcome is not (PocketVault.Infrastructure.Storage.LegacyMigrationOutcome.Failed or PocketVault.Infrastructure.Storage.LegacyMigrationOutcome.ExitRequested);
    }

    private void CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        var open = menu.Items.Add(Loc.Get("App_AbrirPocketVault"));
        var lockVault = menu.Items.Add(Loc.Get("App_BloquearCofre"));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = menu.Items.Add(Loc.Get("Activation_Sair"));
        open.Click += (_, _) => Dispatcher.Invoke(ShowWindow);
        lockVault.Click += async (_, _) => { if (_shell is not null) await _shell.LockAsync(); };
        exit.Click += (_, _) => Dispatcher.Invoke(ExitApplication);
        using var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/PocketVault.MultiSize.ico")).Stream;
        using var sourceIcon = new Icon(iconStream);
        _tray = new Forms.NotifyIcon { Icon = (Icon)sourceIcon.Clone(), Text = "PocketVault", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(ShowWindow);
        _shell!.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(ShellViewModel.IsUnlocked)) lockVault.Enabled = _shell.IsUnlocked; };
        lockVault.Enabled = false;
    }

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (_isExiting) return;
        e.Cancel = true;
        if (_shell is not null) await _shell.LockAsync();
        _window?.Hide();
    }

    /// <summary>Põe a janela à frente do utilizador, venha o pedido do tabuleiro ou de outra instância. <c>Show</c> vem antes de <c>Activate</c> (escondida no tabuleiro a janela não aceita foco) e o estado só se mexe se estiver minimizada.</summary>
    private void ShowWindow()
    {
        if (_window is null || _isExiting) return;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private async void ExitApplication() => await ExitApplicationAsync();

    private Task ExitApplicationOnDispatcherAsync()
    {
        if (Dispatcher.CheckAccess()) return ExitApplicationAsync();
        return Dispatcher.InvokeAsync(ExitApplicationAsync, DispatcherPriority.Send).Task.Unwrap();
    }

    private async Task ExitApplicationAsync()
    {
        if (_isExiting) return;
        _isExiting = true;
        _safetyNet?.Dispose();
        _autoLockTimer?.Stop();
        _operations?.BeginShutdown();
        if (_window is not null) _window.IsEnabled = false;
        if (_tray?.ContextMenuStrip is not null) _tray.ContextMenuStrip.Enabled = false;
        try
        {
            if (_operations is not null)
            {
                // No deadline: a user-requested exit keeps the guarantee documented in
                // docs/shutdown-lifecycle.md, where admitted critical work runs to completion.
                await _operations.ShutdownAsync(
                    async () => { if (_shell is not null) await _shell.DisposeAsync(); },
                    () => Task.CompletedTask);
            }
        }
        finally
        {
            // Só depois de a sessão fechar: enquanto a aplicação drena operações, uma
            // segunda instância ainda não deve poder abrir o mesmo cofre.
            _instance?.Dispose(); _instance = null;
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _diagnosticBridge?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _autoLockTimer?.Stop();
        _tray?.Dispose();
        _operations?.Dispose();
        base.OnExit(e);
    }
}
