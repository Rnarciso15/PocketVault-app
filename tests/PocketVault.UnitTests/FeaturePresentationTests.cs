// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Backups;
using PocketVault.Core.Security;

namespace PocketVault.UnitTests;

public sealed class FeaturePresentationTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(20)]
    [InlineData(256)]
    public void GeneratorUsesRequestedLengthWithoutCopying(int length)
    {
        var clipboard = new TestClipboard();
        var vm = new GeneratorViewModel(clipboard, () => true, _ => Task.FromResult(true), _ => { }) { Length = length };
        vm.Generate();
        Assert.True(vm.Password.Length == length);
        Assert.Equal(0, clipboard.Copies);
        vm.Clear();
        Assert.False(vm.HasPassword);
    }
    [Fact]
    public void GeneratorRejectsEmptyGroupsAndCannotGenerateWhileLocked()
    {
        var unlocked = true;
        var vm = new GeneratorViewModel(new TestClipboard(), () => unlocked, _ => Task.FromResult(true), _ => { })
        { Uppercase = false, Lowercase = false, Digits = false, Symbols = false };
        vm.Generate(); Assert.False(vm.HasPassword);
        // Com o cofre fechado nem mexer numa opção gera: a página passou a gerar sozinha ao mexer nelas.
        unlocked = false; vm.Uppercase = true;
        vm.Generate(); Assert.False(vm.HasPassword);
    }
    [Fact]
    public async Task GeneratorTransfersOnceAndClearsResult()
    {
        var transferred = 0;
        var vm = new GeneratorViewModel(new TestClipboard(), () => true, _ => { transferred++; return Task.FromResult(true); }, _ => { });
        vm.Generate(); await vm.UseCommand.ExecuteAsync(); await vm.UseCommand.ExecuteAsync();
        Assert.Equal(1, transferred); Assert.False(vm.HasPassword);
    }
    [Fact]
    public async Task BackupRestoreRequiresConfirmationAndLocksFirst()
    {
        var service = new TestBackups(); var dialogs = new TestDialogs(); var unlocked = true;
        var vm = new BackupsViewModel(service, () => unlocked, () => { unlocked = false; service.Locked = true; return Task.CompletedTask; }, dialogs, _ => { });
        await vm.RefreshAsync(); vm.Selected = vm.Items[0];
        // The command is the only way in, so a restore can never skip the confirmation.
        await vm.RestoreCommand.ExecuteAsync(); Assert.Equal(0, service.Restores);
        Assert.Equal(1, dialogs.Confirmations);
        dialogs.Confirm = true; await vm.RestoreCommand.ExecuteAsync();
        Assert.Equal(1, service.Restores); Assert.False(unlocked);
    }
    [Fact]
    public async Task LateBackupListDoesNotRepopulateAfterLock()
    {
        var service = new TestBackups { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var vm = new BackupsViewModel(service, () => true, () => Task.CompletedTask, new TestDialogs(), _ => { });
        var refresh = vm.RefreshAsync(); vm.Clear();
        service.Pending.SetResult([new("synthetic.pvbak", DateTimeOffset.UtcNow, 1)]);
         await refresh; Assert.True(service.CancellationObserved); Assert.Empty(vm.Items);
    }
    [Fact]
    public async Task BackupLoadingReflectsPendingOperationAndClearsAfterCompletion()
    {
        var service = new TestBackups { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var vm = new BackupsViewModel(service, () => true, () => Task.CompletedTask, new TestDialogs(), _ => { });
        var refresh = vm.RefreshCommand.ExecuteAsync();
        Assert.True(vm.RefreshCommand.IsExecuting);

        // Espera-se pelo estado e não por um relógio (a garantia é «o ocupado acaba por aparecer», não «em 225 ms»;
        // amostrar após dormir depende do escalonamento sob carga). São duas revelações atrasadas independentes
        // (comando e lista), cada uma esperada no seu notificador.
        await WaitFor(vm.RefreshCommand, nameof(vm.RefreshCommand.IsBusyVisible), () => vm.RefreshCommand.IsBusyVisible);
        await WaitFor(vm, nameof(vm.IsLoadingVisible), () => vm.IsLoadingVisible);
        Assert.True(vm.RefreshCommand.IsBusyVisible);
        Assert.True(vm.IsLoadingVisible);
        service.Pending.SetResult([new("synthetic.pvbak", DateTimeOffset.UtcNow, 1)]);
        await refresh;
        Assert.False(vm.RefreshCommand.IsExecuting);
        Assert.False(vm.RefreshCommand.IsBusyVisible);
        Assert.False(vm.IsLoadingVisible);
        Assert.True(vm.HasItems);
    }
    /// <summary>
    /// Espera que uma propriedade fique verdadeira, ouvindo em vez de dormir.
    /// </summary>
    /// <remarks>O limite só evita que o teste fique pendurado e é generoso de propósito; não faz parte do que se afirma.</remarks>
    private static async Task WaitFor(INotifyPropertyChanged source, string propertyName, Func<bool> condition, int seconds = 30)
    {
        if (condition()) return;
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == propertyName && condition()) reached.TrySetResult();
        }
        source.PropertyChanged += OnChanged;
        try
        {
            if (condition()) return;
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(seconds));
        }
        finally { source.PropertyChanged -= OnChanged; }
    }

    internal sealed class TestClipboard : IClipboardService
    {
        public int Copies;
        public int LastLength;
        public TimeSpan LastLifetime;
        public Task CopyAsync(ReadOnlyMemory<char> value, TimeSpan lifetime, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Copies++; LastLength = value.Length; LastLifetime = lifetime; return Task.CompletedTask; }
        public Task ClearIfOwnedAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    internal sealed class TestDialogs : IUiDialogService
    {
        public bool Confirm;
        public int Confirmations;
        public string? LastConfirmMessage;
        /// <summary>O título da última confirmação: a eliminação diz o nome da entrada no título.</summary>
        public string? LastConfirmTitle;
        /// <summary>Holds the dialog open so a test can observe the UI while it is still asking.</summary>
        public Task? Gate;
        /// <summary>Respostas em fila, para fluxos com mais do que uma confirmação.</summary>
        /// <remarks>Para o restauro parcial, que faz duas perguntas e precisa de «sim» à primeira e «não» à segunda.</remarks>
        public readonly Queue<bool> ConfirmAnswers = new();

        public async Task<bool> ConfirmAsync(string message, string title = "Tens a certeza?", string confirmLabel = "Continuar")
        {
            Confirmations++; LastConfirmMessage = message; LastConfirmTitle = title;
            if (Gate is not null) await Gate;
            return ConfirmAnswers.Count > 0 ? ConfirmAnswers.Dequeue() : Confirm;
        }
        public Task<DraftDecision> ResolveDraftAsync(string title = "PocketVault") => Task.FromResult(DraftDecision.Cancel);

        /// <summary>A resposta ao diálogo do nome de uma pasta. Null é cancelar.</summary>
        public string? FolderName;
        public int FolderNameQuestions;
        public string? LastFolderAsked;
        public int LastFolderCount;
        public Action? OnFolderQuestion;
        public Task<string?> AskFolderNameAsync(string currentName, int entryCount)
        {
            OnFolderQuestion?.Invoke();
            FolderNameQuestions++; LastFolderAsked = currentName; LastFolderCount = entryCount;
            return Task.FromResult(FolderName);
        }

        public int Informations;
        public string? LastInformMessage;
        public Task InformAsync(string message, string title = "PocketVault")
        {
            Informations++; LastInformMessage = message; return Task.CompletedTask;
        }

        public bool WantsPartialRestore;
        public int MissingDocumentQuestions;
        public IReadOnlyList<PocketVault.Core.Vaults.MissingDocument>? LastMissingAsked;
        public Task<bool> AskAboutMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing)
        {
            MissingDocumentQuestions++; LastMissingAsked = missing; return Task.FromResult(WantsPartialRestore);
        }

        public int MissingDocumentViews;
        public IReadOnlyList<PocketVault.Core.Vaults.MissingDocument>? LastMissingShown;
        public Task ShowMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing, Guid backupId, DateTimeOffset restoredUtc)
        {
            MissingDocumentViews++; LastMissingShown = missing; return Task.CompletedTask;
        }

        public OpenOutsideDecision OpenOutsideAnswer = OpenOutsideDecision.Cancel;
        public int OpenOutsideQuestions;
        public Task<OpenOutsideDecision> AskAboutOpeningOutsideAsync(string fileName)
        {
            OpenOutsideQuestions++; return Task.FromResult(OpenOutsideAnswer);
        }

        public string? MasterPassword = "synthetic";
        public int PasswordPrompts;

        /// <summary>Corre enquanto o diálogo da password está aberto, antes de ele responder.</summary>
        /// <remarks>Simula o bloqueio automático a disparar com o modal à espera (o `DispatcherTimer` continua a bater durante um `ShowDialog`).</remarks>
        public Func<Task>? WhileAskingForPassword;

        public async Task<string?> RequestMasterPasswordAsync(string reason)
        {
            PasswordPrompts++;
            if (WhileAskingForPassword is not null) await WhileAskingForPassword();
            return MasterPassword;
        }
    }
    internal sealed class TestBackups : IBackupService
    {
        public bool Locked; public int Restores; public bool CancellationObserved;
        public bool FailCreate; public int Creates;
        public TaskCompletionSource<IReadOnlyList<BackupDescriptor>>? Pending;
        /// <summary>A lista a devolver, quando o teste precisa de mais do que um backup sintético.</summary>
        public IReadOnlyList<BackupDescriptor>? Listed;
        public bool FailList;
        public async Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default)
        {
            if (FailList) throw new IOException("synthetic list failure");
            if (Listed is not null) return Listed;
            if (Pending is null) return [new("synthetic.pvbak", DateTimeOffset.UtcNow, 1)];
            try { return await Pending.Task.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { CancellationObserved = true; throw; }
        }
        public Action? DuringCreate;
        public Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default)
        {
            Creates++;
            DuringCreate?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailCreate) throw new IOException("synthetic backup failure");
            return Task.FromResult(new BackupDescriptor("synthetic.pvbak", DateTimeOffset.UtcNow, 1));
        }
        public readonly List<string> Deleted = [];
        public Task DeleteAsync(string fileName, CancellationToken cancellationToken = default) { Deleted.Add(fileName); return Task.CompletedTask; }
        public Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default) { Assert.True(Locked && confirmed); Restores++; return Task.CompletedTask; }
    }
}
