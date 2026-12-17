// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.App.Views;
using PocketVault.Core.Security;
using PocketVault.Application.Security;

using Button = System.Windows.Controls.Button;
using Size = System.Windows.Size;

namespace PocketVault.UnitTests;

/// <summary>
/// Definições › Segurança: as escolhas guardadas ao mudar pelo mesmo caminho do antigo Aplicar,
/// desativar os dois passos com confirmação, e os diálogos de password e de inscrição por cima dos
/// comandos de sempre. Só cofres e códigos sintéticos.
/// </summary>
public sealed class SecurityPageTests
{
    [Fact]
    public async Task ChangingASettingSavesItAndConfiguresTheLockLikeApplyDid()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var security = fixture.Shell.Security;
        var saves = fixture.SettingsStore.Saves;

        security.SelectedMinutes = 15;
        await security.WhenSettingsSavedAsync();
        security.SelectedLockOnMinimize = true;
        await security.WhenSettingsSavedAsync();
        security.SelectedClipboardSeconds = 120;
        await security.WhenSettingsSavedAsync();

        Assert.Equal(saves + 3, fixture.SettingsStore.Saves);
        var stored = await fixture.SettingsStore.LoadAsync();
        Assert.Equal(new AutoLockSettings(15, true, 120), stored);
        // O bloqueio passou a usar os valores novos: a próxima cópia dura 120 s.
        fixture.Shell.Generator.GenerateCommand.Execute(null);
        await ((AsyncRelayCommand)fixture.Shell.Generator.CopyCommand).ExecuteAsync();
        Assert.Equal(TimeSpan.FromSeconds(120), fixture.Clipboard.LastLifetime);
    }

    [Fact]
    public async Task SelectingTheValueAlreadyInForceSavesNothing()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var saves = fixture.SettingsStore.Saves;

        fixture.Shell.Security.SelectedMinutes = fixture.Shell.Security.Minutes;
        await fixture.Shell.Security.WhenSettingsSavedAsync();

        Assert.Equal(saves, fixture.SettingsStore.Saves);
    }

    /// <summary>Mudanças seguidas não gravam em paralelo, e a última escolha é a que fica.</summary>
    [Fact]
    public async Task QuickChangesAreSavedOneAtATimeAndTheLastOneWins()
    {
        var store = new GatedStore();
        var (security, autoLock) = Build(store);

        security.SelectedMinutes = 15;
        security.SelectedMinutes = 30;
        security.SelectedClipboardSeconds = 60;
        Assert.Equal(1, store.Started);
        store.Release();
        await security.WhenSettingsSavedAsync();

        Assert.Equal(2, store.Started);
        Assert.Equal(1, store.MaximumConcurrent);
        Assert.Equal(new AutoLockSettings(30, false, 60), store.Saved);
        Assert.Equal(store.Saved, autoLock.Settings);
    }

    [Fact]
    public async Task LockingWhileSettingsSaveIsInFlightDoesNotReconfigureTheAutoLock()
    {
        var store = new GatedStore();
        var statuses = new List<string>();
        var (security, autoLock) = Build(store, statuses);
        security.SelectedMinutes = 30;

        security.Clear();
        store.Release();
        await security.WhenSettingsSavedAsync();

        Assert.Equal(5, autoLock.Settings.Minutes);
        Assert.DoesNotContain("✓ Definições de bloqueio guardadas", statuses);
    }

    [Fact]
    public async Task ASelectionQueuedAfterLockWaitsForTheCancelledSaveThenRuns()
    {
        var store = new GatedStore();
        var (security, autoLock) = Build(store);
        security.SelectedMinutes = 15;
        var allSaves = security.WhenSettingsSavedAsync();
        security.Clear();
        security.SelectedMinutes = 30;
        store.Release(1);
        await store.SecondSaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(allSaves.IsCompleted);
        store.Release(2);
        await allSaves;

        Assert.Equal(2, store.Started);
        Assert.Equal(new AutoLockSettings(30), store.Saved);
        Assert.Equal(store.Saved, autoLock.Settings);
    }

    [Fact]
    public async Task AFailedSaveAfterLockDoesNotReplaceTheLockStatus()
    {
        var store = new GatedStore { Fail = true };
        var statuses = new List<string>();
        var (security, autoLock) = Build(store, statuses);
        security.SelectedMinutes = 30;
        security.Clear();
        store.Release();
        await security.WhenSettingsSavedAsync();

        Assert.Equal(5, autoLock.Settings.Minutes);
        Assert.DoesNotContain("Não foi possível guardar as definições.", statuses);
    }

    /// <summary>Uma gravação falhada devolve a página aos valores em vigor, em vez de mostrar outros.</summary>
    [Fact]
    public async Task AFailedSaveRevertsThePageToTheSettingsInForce()
    {
        var store = new GatedStore { Fail = true };
        var statuses = new List<string>();
        var (security, autoLock) = Build(store, statuses);
        store.Release();

        security.SelectedMinutes = 30;
        await security.WhenSettingsSavedAsync();

        Assert.Equal(5, security.SelectedMinutes);
        Assert.Equal(5, autoLock.Settings.Minutes);
        Assert.Contains("Não foi possível guardar as definições.", statuses);
    }

    [Fact]
    public async Task ReadingTheSettingsFromTheVaultNeverWritesThemBack()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var saves = fixture.SettingsStore.Saves;

        await fixture.Shell.Security.ReloadFromVaultAsync();
        await fixture.Shell.Security.WhenSettingsSavedAsync();

        Assert.Equal(saves, fixture.SettingsStore.Saves);
    }

    [Fact]
    public async Task DisablingTwoStepVerificationAsksFirstWithCancelAsTheSafeAnswer()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        fixture.Totp.Trusted = true;
        await fixture.UnlockAsync();
        await fixture.Shell.NavigateAsync("Segurança");
        var security = fixture.Shell.Security;
        Assert.True(security.IsTotpEnrolled);
        Assert.Equal("Ligada", security.TotpStateText);

        fixture.Dialogs.Confirm = false;
        await security.DisableTotpCommand.ExecuteAsync();
        Assert.False(fixture.Totp.WasDisabled);
        Assert.True(security.IsTotpEnrolled);
        Assert.Equal("Desativar a verificação em dois passos?", fixture.Dialogs.LastConfirmTitle);

        fixture.Dialogs.Confirm = true;
        await security.DisableTotpCommand.ExecuteAsync();
        Assert.True(fixture.Totp.WasDisabled);
        Assert.False(security.IsTotpEnrolled);
        Assert.Equal("Desligada", security.TotpStateText);
    }

    [Fact]
    public async Task LockingTheVaultDiscardsPendingTotpEnrolment()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var security = fixture.Shell.Security;

        await security.StartEnrolmentCommand.ExecuteAsync();
        Assert.True(security.IsEnrolling);
        Assert.NotNull(security.EnrolmentSecret);
        var pendingSecret = Assert.IsType<PocketVault.Core.Vaults.TotpEnrolment>(fixture.Totp.LastEnrolment).Secret;

        await fixture.Shell.LockAsync();

        Assert.False(security.IsEnrolling);
        Assert.Null(security.EnrolmentSecret);
        Assert.Null(security.EnrolmentUri);
        Assert.Empty(security.ConfirmationCode);
        Assert.All(pendingSecret, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task LockingDuringTotpConfirmationDoesNotZeroTheSecretStillInUse()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var security = fixture.Shell.Security;
        fixture.Totp.HoldConfirmation = true;

        await security.StartEnrolmentCommand.ExecuteAsync();
        security.ConfirmationCode = fixture.Totp.ExpectedCode;
        var pendingSecret = Assert.IsType<PocketVault.Core.Vaults.TotpEnrolment>(fixture.Totp.LastEnrolment).Secret;
        var confirmation = security.ConfirmEnrolmentCommand.ExecuteAsync();
        await fixture.Totp.ConfirmationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await fixture.Shell.LockAsync();
        Assert.All(pendingSecret, value => Assert.Equal(0, value));

        fixture.Totp.ReleaseConfirmation.TrySetResult();
        await confirmation;

        Assert.Equal(Enumerable.Repeat((byte)0xA5, 20), fixture.Totp.SecretObservedAfterConfirmation);
        Assert.NotSame(pendingSecret, fixture.Totp.ConfirmedEnrolment!.Secret);
        Assert.All(fixture.Totp.ConfirmedEnrolment.Secret, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task CancellingTotpConfirmationCancelsTheInFlightPersistence()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var security = fixture.Shell.Security;
        fixture.Totp.HoldConfirmation = true;
        fixture.Totp.HonorConfirmationCancellation = true;

        await security.StartEnrolmentCommand.ExecuteAsync();
        security.ConfirmationCode = fixture.Totp.ExpectedCode;
        var confirmation = security.ConfirmEnrolmentCommand.ExecuteAsync();
        await fixture.Totp.ConfirmationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(security.StartEnrolmentCommand.CanExecute(null));

        await security.CancelEnrolmentCommand.ExecuteAsync();
        fixture.Totp.ReleaseConfirmation.TrySetResult();
        await confirmation;

        Assert.False(fixture.Totp.Enrolled);
        Assert.False(security.IsTotpEnrolled);
        Assert.False(security.IsEnrolling);
        Assert.Null(security.EnrolmentSecret);
    }

    [Fact]
    public async Task CancellingAfterTheStoreCommitReconcilesTheEnrolledState()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var security = fixture.Shell.Security;
        fixture.Totp.HoldConfirmation = true;

        await security.StartEnrolmentCommand.ExecuteAsync();
        security.ConfirmationCode = fixture.Totp.ExpectedCode;
        var confirmation = security.ConfirmEnrolmentCommand.ExecuteAsync();
        await fixture.Totp.ConfirmationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await security.CancelEnrolmentCommand.ExecuteAsync();
        fixture.Totp.ReleaseConfirmation.TrySetResult();
        await confirmation;

        Assert.True(fixture.Totp.Enrolled);
        Assert.True(security.IsTotpEnrolled);
        Assert.False(security.IsEnrolling);
        Assert.Null(security.EnrolmentSecret);
    }

    [Fact]
    public void ThePasswordDialogKeepsARefusalInsideAndClearsTheFieldsEitherWay()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var dialog = new ChangeMasterPasswordDialog(fixture.Shell);
                var boxes = new[] { "CurrentMaster", "NewMaster", "ConfirmMaster" }.Select(name => (RevealablePasswordBox)dialog.FindName(name)).ToArray();
                boxes[0].SetPassword("synthetic-current");
                boxes[1].SetPassword("synthetic-new-1");
                boxes[2].SetPassword("synthetic-new-2");

                WpfTestHost.Pump(dialog.ChangeAsync());
                var error = (ContentControl)dialog.FindName("ErrorText");
                Assert.Equal(Visibility.Visible, error.Visibility);
                Assert.Equal("A confirmação não coincide.", error.Content);
                Assert.False(dialog.Changed);
                Assert.All(boxes, box => Assert.Empty(box.Password));
                DesignSystemTests.Render((FrameworkElement)dialog.Content, "Seguranca-alterar-erro", new Size(480, 480));
                DesignSystemTests.Render((FrameworkElement)dialog.Content, "Seguranca-alterar-erro", new Size(480, 480), 1.5);

                boxes[0].SetPassword("synthetic-current");
                boxes[1].SetPassword("synthetic-new");
                boxes[2].SetPassword("synthetic-new");
                WpfTestHost.Pump(dialog.ChangeAsync());
                Assert.True(dialog.Changed);
                Assert.All(boxes, box => Assert.Empty(box.Password));
                Assert.Equal("✓ Palavra-passe principal alterada", fixture.Shell.Status);
                dialog.Close();
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    [Fact]
    public void TheEnrolmentDialogWarnsFirstShowsTheCodeThenAndClosingDiscardsTheSecret()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var security = fixture.Shell.Security;
                var dialog = new TotpEnrolmentDialog(fixture.Shell);
                var content = (FrameworkElement)dialog.Content;
                Assert.Equal(Visibility.Visible, ((FrameworkElement)dialog.FindName("IntroStep")).Visibility);
                Assert.False(security.IsEnrolling);
                DesignSystemTests.Render(content, "Seguranca-mfa1", new Size(520, 360));

                var continueButton = (Button)dialog.FindName("ContinueButton");
                WpfTestHost.Pump(((AsyncRelayCommand)continueButton.Command).ExecuteAsync());
                Assert.True(security.IsEnrolling);
                Assert.Equal(Visibility.Visible, ((FrameworkElement)dialog.FindName("CodeStep")).Visibility);
                DesignSystemTests.Render(content, "Seguranca-mfa2", new Size(520, 480));
                DesignSystemTests.Render(content, "Seguranca-mfa2", new Size(520, 480), 1.5);

                security.ConfirmationCode = "000000";
                WpfTestHost.Pump(security.ConfirmEnrolmentCommand.ExecuteAsync());
                Assert.True(security.HasTotpMessage);
                Assert.False(security.ShowTotpMessageOnPage);
                Assert.False(security.IsTotpEnrolled);

                dialog.Close();
                WpfTestHost.Pump(Task.Delay(20));
                Assert.False(security.IsEnrolling);
                Assert.Null(security.EnrolmentSecret);
                Assert.False(security.IsTotpEnrolled);
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    [Fact]
    public void TheSecurityTabRendersBothStatesWithoutInlinePasswordFields()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            fixture.Totp.Enrolled = true;
            fixture.Totp.Trusted = true;
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Segurança"));
                var content = (FrameworkElement)window.Content;
                BackupsPageTests.RenderEverywhere(content, "Seguranca-ligada");
                var view = BackupsPageTests.Descendants(content).OfType<SecurityView>().Single();
                WindowLayout.Apply(content, 1180, 720);
                BackupsPageTests.Layout(content, new Size(1180, 720));

                Assert.Empty(BackupsPageTests.Descendants(view).OfType<RevealablePasswordBox>());
                Assert.Equal(Visibility.Visible, ((Button)view.FindName("DisableTotpButton")).Visibility);
                Assert.Equal(fixture.Shell.Security.AllowedMinutes.Count, ((ComboBox)view.FindName("MinutesBox")).Items.Count);
                Assert.Equal(fixture.Shell.Security.SelectedMinutes, ((ComboBox)view.FindName("MinutesBox")).SelectedItem);
                Assert.True(((CheckBox)view.FindName("MinimizeSwitch")).IsTabStop);

                fixture.Dialogs.Confirm = true;
                WpfTestHost.Pump(fixture.Shell.Security.DisableTotpCommand.ExecuteAsync());
                BackupsPageTests.RenderEverywhere(content, "Seguranca-desligada");
                BackupsPageTests.Layout(content, new Size(1180, 720));
                Assert.Equal(Visibility.Visible, ((Button)view.FindName("EnableTotpButton")).Visibility);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    private static (SecurityViewModel Security, AutoLockController AutoLock) Build(ISecuritySettingsStore store, List<string>? statuses = null)
    {
        var initial = new AutoLockSettings(5);
        var autoLock = new AutoLockController(new PocketVault.Application.Vaults.VaultSessionManager(new PresentationFixture.FakeVault()), new PresentationFixture.FakeClock(), initial);
        return (new SecurityViewModel(autoLock, store, initial, message => statuses?.Add(message)), autoLock);
    }

    /// <summary>Um armazém que só termina a primeira gravação quando o teste deixa.</summary>
    private sealed class GatedStore : ISecuritySettingsStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<int, TaskCompletionSource> _saveGates = [];
        private bool _releaseAll;
        private int _concurrent;
        public int Started;
        public int MaximumConcurrent;
        public bool Fail;
        public AutoLockSettings? Saved;

        public TaskCompletionSource SecondSaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release()
        {
            lock (_gate)
            {
                _releaseAll = true;
                foreach (var saveGate in _saveGates.Values) saveGate.TrySetResult();
            }
        }

        public void Release(int saveNumber)
        {
            lock (_gate)
            {
                if (!_saveGates.TryGetValue(saveNumber, out var saveGate))
                    _saveGates[saveNumber] = saveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                saveGate.TrySetResult();
            }
        }

        public Task<AutoLockSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Saved ?? new AutoLockSettings(5));

        public async Task SaveAsync(AutoLockSettings settings, CancellationToken cancellationToken = default)
        {
            var saveNumber = Interlocked.Increment(ref Started);
            MaximumConcurrent = Math.Max(MaximumConcurrent, ++_concurrent);
            Task gate;
            lock (_gate)
            {
                if (!_saveGates.TryGetValue(saveNumber, out var saveGate))
                    _saveGates[saveNumber] = saveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (_releaseAll) saveGate.TrySetResult();
                gate = saveGate.Task;
            }
            if (saveNumber == 2) SecondSaveStarted.TrySetResult();
            try
            {
                await gate;
                if (Fail) throw new IOException("synthetic");
                Saved = settings;
            }
            finally { _concurrent--; }
        }
    }
}
