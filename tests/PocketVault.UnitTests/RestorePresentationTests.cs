// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Backups;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// A sequência de perguntas de um restauro, e o aviso que fica depois de um parcial.
/// </summary>
/// <remarks>
/// Protegem a ordem, não a aparência: a password é pedida antes de preparar, «Restaurar parcialmente» é uma
/// ação separada de «Cancelar» com confirmação própria, e desistir em qualquer ponto não promove nada.
/// </remarks>
public sealed class RestorePresentationTests
{
    private static MissingDocument Missing(string name, long bytes = 4096) =>
        new(Guid.NewGuid(), Guid.NewGuid(), name, bytes);

    [Fact]
    public async Task ACompleteRestoreNeverAsksAboutMissingDocuments()
    {
        var restore = new FakeCoordinator(Plan());
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.PasswordPrompts);
        Assert.Equal(0, dialogs.MissingDocumentQuestions);
        Assert.True(restore.Preparation!.Completed);
        Assert.False(restore.Preparation.AllowedPartial);
    }

    [Fact]
    public async Task NothingIsPreparedWhenThePasswordDialogIsCancelled()
    {
        var restore = new FakeCoordinator(Plan());
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true, MasterPassword = null };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(0, restore.Preparations);
        Assert.Equal("Restauro cancelado.", page.LastStatus);
    }

    /// <summary>
    /// Uma cópia danificada — num registo cifrado ou na estrutura — diz-se em linguagem comum, com
    /// a garantia de que o cofre atual não mudou, e o cofre não chega a ser bloqueado.
    /// </summary>
    [Theory]
    [InlineData("integridade")]
    [InlineData("estrutura")]
    public async Task ADamagedBackupIsRefusedInPlainWordsWithoutLockingTheVault(string damage)
    {
        var restore = new FakeCoordinator(Plan())
        {
            Failure = damage == "integridade"
                ? new BackupIntegrityException("entrada", 7, new PocketVault.Core.Cryptography.VaultAuthenticationException())
                : new FullBackupFormatException("A base de dados do backup não passa na verificação de integridade.")
        };
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true, MasterPassword = "synthetic-palavra-passe" };
        var locks = 0;
        var page = Page(restore, dialogs, () => { locks++; return Task.CompletedTask; });

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(BackupsViewModel.DamagedBackupMessage, page.LastStatus);
        Assert.Equal("Esta cópia de segurança está danificada e não pode ser restaurada. O cofre atual não foi alterado.", page.LastStatus);
        Assert.Equal(0, locks);
        Assert.DoesNotContain("entrada", page.LastStatus);
    }

    [Fact]
    public async Task MissingDocumentsStopTheRestoreAndAreShownWithTheExactList()
    {
        var missing = new[] { Missing("contrato.pdf", 9000), Missing("recibo.pdf") };
        var restore = new FakeCoordinator(Plan(missing));
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true, WantsPartialRestore = false };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.MissingDocumentQuestions);
        Assert.Equal(missing, dialogs.LastMissingAsked);
        Assert.False(restore.Preparation!.Completed);
        Assert.True(restore.Preparation.Disposed);
        Assert.Contains("Nada foi alterado", page.LastStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChoosingPartialStillNeedsAConfirmationOfItsOwn()
    {
        // Duas perguntas, e a segunda não repete a primeira: diz o que se perde e o que fica
        // marcado. Recusar aqui é igual a nunca ter escolhido o parcial.
        var restore = new FakeCoordinator(Plan([Missing("contrato.pdf")]));
        var dialogs = new FeaturePresentationTests.TestDialogs { WantsPartialRestore = true };
        dialogs.ConfirmAnswers.Enqueue(true);      // sim, restaurar esta cópia
        dialogs.ConfirmAnswers.Enqueue(false);     // não, não sem os documentos que faltam
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.MissingDocumentQuestions);
        // Duas: a de sempre, antes de começar, e a do parcial, que diz outra coisa.
        Assert.Equal(2, dialogs.Confirmations);
        Assert.Contains("marcado como incompleto", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.False(restore.Preparation!.Completed);
    }

    [Fact]
    public async Task ConfirmingThePartialRestorePromotesWithTheFlagSet()
    {
        var restore = new FakeCoordinator(Plan([Missing("contrato.pdf")]));
        var dialogs = new FeaturePresentationTests.TestDialogs { WantsPartialRestore = true, Confirm = true };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.True(restore.Preparation!.Completed);
        Assert.True(restore.Preparation.AllowedPartial);
        Assert.Contains("sem 1 documento", page.LastStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AVaultThatCannotRecordTheMarkIsNotRestoredPartially()
    {
        // A regra que fecha o caso: um restauro incompleto sem registo não é feito. Dizer-se-ia
        // ao utilizador que correu bem, e a falta apareceria meses depois ao abrir um anexo.
        var restore = new FakeCoordinator(Plan([Missing("contrato.pdf")])) { CanRecord = false };
        var dialogs = new FeaturePresentationTests.TestDialogs { WantsPartialRestore = true, Confirm = true };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Informations);
        Assert.Contains("não é feito", dialogs.LastInformMessage!, StringComparison.Ordinal);
        // Só a confirmação inicial: a do parcial nunca chega a ser feita.
        Assert.Equal(1, dialogs.Confirmations);
        Assert.False(restore.Preparation!.Completed);
    }

    [Fact]
    public async Task TheVaultIsOnlyLockedOnceTheDecisionIsTaken()
    {
        // Bloquear antes de perguntar faria o utilizador esperar de porta fechada por um
        // trabalho que ainda pode ser cancelado — e preparar não toca no cofre em uso.
        var restore = new FakeCoordinator(Plan([Missing("contrato.pdf")]));
        var dialogs = new FeaturePresentationTests.TestDialogs { WantsPartialRestore = false };
        var locks = 0;
        var page = Page(restore, dialogs, () => { locks++; return Task.CompletedTask; });

        await page.RestoreCommand.ExecuteAsync(null);
        Assert.Equal(0, locks);

        var second = new FakeCoordinator(Plan());
        var page2 = Page(second, new FeaturePresentationTests.TestDialogs { Confirm = true }, () => { locks++; return Task.CompletedTask; });
        await page2.RestoreCommand.ExecuteAsync(null);
        Assert.Equal(1, locks);
    }

    [Fact]
    public async Task VerificationProgressReachesTheStatusLine()
    {
        var restore = new FakeCoordinator(Plan())
        {
            Progress =
            [
                new RestoreProgress(RestorePhase.Staging, 50, 100, 0, 2, "vault.db"),
                new RestoreProgress(RestorePhase.Verifying, 60, 100, 1, 2, "contrato.pdf")
            ]
        };
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Contains(page.AllStatuses, status => status.Contains("A preparar", StringComparison.Ordinal));
        Assert.Contains(page.AllStatuses, status => status.Contains("A verificar 2/2: contrato.pdf", StringComparison.Ordinal));
    }

    /// <summary>
    /// Bloquear o cofre antes de promover cancela o restauro que o bloqueio devia acompanhar.
    /// </summary>
    /// <remarks>
    /// <para>Cadeia: `RestoreAsync` guarda o seu `CancellationTokenSource` em `_operationCancellation`,
    /// chama `_lock()` (`ShellViewModel.LockAsync` -> `BackupPage.Clear()` -> `Cancel()`) e passa o
    /// mesmo token a `CompleteAsync`, que cancela <b>antes de trocar a base de dados</b>. O resultado
    /// (cofre bloqueado, base intacta, «Restauro cancelado.») parece uma desistência do utilizador;
    /// é determinístico, não uma corrida. O caminho antigo bloqueava <b>antes</b> de criar o token.</para>
    /// </remarks>
    [Fact]
    public async Task LockingTheVaultMustNotCancelTheRestoreItPrecedes()
    {
        var restore = new FakeCoordinator(Plan());
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        RestorePage? page = null;
        // Exatamente o que o shell faz ao bloquear: limpa a página das cópias.
        page = Page(restore, dialogs, () => { page!.Clear(); return Task.CompletedTask; });

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.True(restore.Preparation!.Completed,
            "O restauro tem de chegar ao fim: o bloqueio faz parte dele, não é uma desistência.");
        Assert.DoesNotContain("cancelado", page.LastStatus, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Restaurar uma cópia anterior aos documentos que lá estão pergunta antes de os apagar.
    /// </summary>
    /// <remarks>
    /// Sem a pergunta, recuar apagaria conteúdo de forma definitiva (a pessoa pode cancelar, exportar e restaurar a seguir).
    /// </remarks>
    [Fact]
    public async Task RestoringOverNewerDocumentsAsksBeforeDeletingThem()
    {
        var restore = new FakeCoordinator(Plan(toReclaim: 2));
        var dialogs = new FeaturePresentationTests.TestDialogs();
        dialogs.ConfirmAnswers.Enqueue(true);      // sim, restaurar esta cópia
        dialogs.ConfirmAnswers.Enqueue(false);     // não, não se apagar os mais recentes
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(2, dialogs.Confirmations);
        Assert.Contains("apaga-os do dispositivo", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.False(restore.Preparation!.Completed);
        Assert.True(restore.Preparation.Disposed);
        Assert.Contains("Nada foi alterado", page.LastStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmingItRestoresAndSaysHowManyWereDeleted()
    {
        var restore = new FakeCoordinator(Plan(toReclaim: 2));
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.True(restore.Preparation!.Completed);
        Assert.Contains("2 documento(s) mais recente(s) foram apagados", page.LastStatus, StringComparison.Ordinal);
    }

    /// <summary>Sem nada para apagar, não há pergunta a mais.</summary>
    [Fact]
    public async Task ARestoreThatDiscardsNothingAsksNothingExtra()
    {
        var restore = new FakeCoordinator(Plan());
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        var page = Page(restore, dialogs);

        await page.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Confirmations);
        Assert.True(restore.Preparation!.Completed);
        Assert.DoesNotContain("apagados", page.LastStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AVaultWithNoMarkShowsNoWarning()
    {
        var health = new FakeHealth(null);
        var dialogs = new FeaturePresentationTests.TestDialogs();
        var banner = new RestoreHealthViewModel(health, dialogs, _ => { });

        await banner.RefreshAsync();

        Assert.False(banner.IsIncomplete);
        Assert.False(banner.ShowMissingCommand.CanExecute(null));
    }

    [Fact]
    public async Task AMarkedVaultShowsTheCountAndOpensTheList()
    {
        var missing = new[] { Missing("contrato.pdf"), Missing("recibo.pdf"), Missing("fatura.pdf") };
        var health = new FakeHealth(new VaultRestoreHealth(Guid.NewGuid(), DateTimeOffset.UtcNow, missing));
        var dialogs = new FeaturePresentationTests.TestDialogs();
        var banner = new RestoreHealthViewModel(health, dialogs, _ => { });

        await banner.RefreshAsync();

        Assert.True(banner.IsIncomplete);
        Assert.Equal(3, banner.MissingCount);
        Assert.Equal("Restauro incompleto: faltam 3 documentos.", banner.Headline);
        Assert.Equal(3, banner.Missing.Count);

        await banner.ShowMissingCommand.ExecuteAsync(null);
        Assert.Equal(1, dialogs.MissingDocumentViews);
        Assert.Equal(missing, dialogs.LastMissingShown);
    }

    [Fact]
    public async Task OneMissingDocumentIsSaidInTheSingular()
    {
        var health = new FakeHealth(new VaultRestoreHealth(Guid.NewGuid(), DateTimeOffset.UtcNow, [Missing("contrato.pdf")]));
        var banner = new RestoreHealthViewModel(health, new FeaturePresentationTests.TestDialogs(), _ => { });

        await banner.RefreshAsync();

        Assert.Equal("Restauro incompleto: falta 1 documento.", banner.Headline);
    }

    [Fact]
    public async Task TheWarningIsRecalculatedOnEveryUnlockAndNeverDismissed()
    {
        // Não há «dispensar», e a única coisa que o faz desaparecer é ele deixar de ser verdade.
        var health = new FakeHealth(new VaultRestoreHealth(Guid.NewGuid(), DateTimeOffset.UtcNow, [Missing("contrato.pdf")]));
        var banner = new RestoreHealthViewModel(health, new FeaturePresentationTests.TestDialogs(), _ => { });

        await banner.RefreshAsync();
        Assert.True(banner.IsIncomplete);

        await banner.RefreshAsync();
        Assert.True(banner.IsIncomplete);
        Assert.Equal(2, health.Recalculations);

        // A inconsistência resolveu-se lá em baixo; só agora o aviso sai.
        health.Current = null;
        await banner.RefreshAsync();
        Assert.False(banner.IsIncomplete);
        Assert.Empty(banner.Missing);
    }

    [Fact]
    public async Task LockingForgetsTheWarningWithoutResolvingAnything()
    {
        var health = new FakeHealth(new VaultRestoreHealth(Guid.NewGuid(), DateTimeOffset.UtcNow, [Missing("contrato.pdf")]));
        var banner = new RestoreHealthViewModel(health, new FeaturePresentationTests.TestDialogs(), _ => { });
        await banner.RefreshAsync();

        banner.Clear();
        Assert.False(banner.IsIncomplete);

        // E volta, porque o cofre continua marcado.
        await banner.RefreshAsync();
        Assert.True(banner.IsIncomplete);
    }

    [Fact]
    public async Task LateRestoreHealthReadCannotRestoreTheWarningAfterLockClearsIt()
    {
        var pending = new TaskCompletionSource<VaultRestoreHealth?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var health = new FakeHealth(null) { PendingRecalculation = pending };
        var banner = new RestoreHealthViewModel(health, new FeaturePresentationTests.TestDialogs(), _ => { });
        var refresh = banner.RefreshAsync();

        banner.Clear();
        pending.SetResult(new VaultRestoreHealth(Guid.NewGuid(), DateTimeOffset.UtcNow, [Missing("synthetic.pdf")]));
        await refresh;

        Assert.False(banner.IsIncomplete);
        Assert.Empty(banner.Missing);
    }

    [Fact]
    public async Task AFailureReadingTheMarkDoesNotBlockTheVault()
    {
        var health = new FakeHealth(null) { Failure = new IOException("a pen desapareceu") };
        var statuses = new List<string>();
        var banner = new RestoreHealthViewModel(health, new FeaturePresentationTests.TestDialogs(), statuses.Add);

        await banner.RefreshAsync();

        Assert.False(banner.IsIncomplete);
        Assert.Contains(statuses, status => status.Contains("estado do último restauro", StringComparison.Ordinal));
    }

    private static RestorePlan Plan(IReadOnlyList<MissingDocument>? missing = null, int toReclaim = 0) =>
        new(Guid.NewGuid(), Guid.NewGuid(), 2, 2, 0, toReclaim, missing ?? [], []);

    private static RestorePage Page(FakeCoordinator restore, FeaturePresentationTests.TestDialogs dialogs, Func<Task>? lockVault = null) =>
        new(restore, dialogs, lockVault);

    /// <summary>A página de cópias com o restauro por preparação ligado, e o estado observável.</summary>
    private sealed class RestorePage
    {
        private readonly List<string> _statuses = [];
        private readonly BackupsViewModel _page;

        public RestorePage(FakeCoordinator restore, FeaturePresentationTests.TestDialogs dialogs, Func<Task>? lockVault)
        {
            // `Progress<T>` captura o contexto de quem o constrói (o dispatcher na aplicação). Sem dispatcher os relatórios
            // iam para o pool e chegavam depois das asserções: este contexto corre-os no sítio.
            SynchronizationContext.SetSynchronizationContext(new Inline());
            var backups = new FeaturePresentationTests.TestBackups();
            _page = new BackupsViewModel(backups, () => true, lockVault ?? (() => Task.CompletedTask), dialogs, _statuses.Add, restore)
            {
                Selected = new BackupDescriptor("backup-sintetico.pvbak-full", DateTimeOffset.UtcNow, 1024)
            };
        }

        public AsyncRelayCommand RestoreCommand => _page.RestoreCommand;
        public IReadOnlyList<string> AllStatuses => _statuses;
        public string LastStatus => _statuses.Count == 0 ? "" : _statuses[^1];

        /// <summary>O que o `ShellViewModel.LockAsync` faz a esta página ao bloquear o cofre.</summary>
        public void Clear() => _page.Clear();
    }

    private sealed class Inline : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => callback(state);
        public override void Send(SendOrPostCallback callback, object? state) => callback(state);
    }

    private sealed class FakeCoordinator(RestorePlan plan) : IVaultRestoreCoordinator
    {
        public int Preparations;
        public bool CanRecord = true;
        public Exception? Failure;
        public List<RestoreProgress> Progress = [];
        public FakePreparation? Preparation;

        public Task<IRestorePreparation> PrepareAsync(string fileName, string masterPassword,
            IProgress<RestoreProgress>? progress, CancellationToken cancellationToken)
        {
            Preparations++;
            foreach (var step in Progress) progress?.Report(step);
            if (Failure is not null) return Task.FromException<IRestorePreparation>(Failure);
            Preparation = new FakePreparation(plan, CanRecord);
            return Task.FromResult<IRestorePreparation>(Preparation);
        }

        public Task<IRestorePreparation> PrepareForValidationAsync(string fileName, ReadOnlyMemory<byte> masterPassword,
            PocketVault.Core.Vaults.VaultAccess liveSession, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakePreparation(RestorePlan plan, bool canRecord) : IRestorePreparation
    {
        public bool Completed;
        public bool AllowedPartial;
        public bool Disposed;

        public RestorePlan Plan => plan;
        public bool CanRecordPartialRestore => canRecord;

        public Task<RestoreOutcome> CompleteAsync(bool allowPartial, CancellationToken cancellationToken)
        {
            // Como o serviço verdadeiro: verifica o token depois de promover os documentos e **antes** de trocar a base
            // de dados (um duplo que o ignore esconderia o defeito).
            cancellationToken.ThrowIfCancellationRequested();
            Completed = true;
            AllowedPartial = allowPartial;
            return Task.FromResult(new RestoreOutcome(plan.BackupId, plan.DocumentsStaged, 0, 0, plan.DocumentsToReclaim, plan.Missing, null));
        }

        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    private sealed class FakeHealth(VaultRestoreHealth? current) : IRestoreHealthGateway
    {
        public VaultRestoreHealth? Current = current;
        public int Recalculations;
        public Exception? Failure;
        public TaskCompletionSource<VaultRestoreHealth?>? PendingRecalculation;

        public Task<VaultRestoreHealth?> ReadAsync(CancellationToken cancellationToken = default) =>
            Failure is null ? Task.FromResult(Current) : Task.FromException<VaultRestoreHealth?>(Failure);

        public Task<VaultRestoreHealth?> RecalculateAsync(CancellationToken cancellationToken = default)
        {
            Recalculations++;
            if (PendingRecalculation is not null) return PendingRecalculation.Task;
            return Failure is null ? Task.FromResult(Current) : Task.FromException<VaultRestoreHealth?>(Failure);
        }
    }
}
