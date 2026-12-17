// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Documents;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// A página dos documentos: o que ela pergunta antes de fazer, e por que ordem.
/// </summary>
/// <remarks>
/// Verifica-se que nada acontece sem escolha explícita (ficheiro, destino, confirmação), que exportar avisa
/// antes que o resultado é um ficheiro em claro fora do cofre, e que um destino existente nunca é substituído em silêncio.
/// </remarks>
public sealed class DocumentsPresentationTests
{
    [Fact]
    public async Task NothingIsImportedWhenNoFileIsChosen()
    {
        var page = Page(out var gateway, out _, out var picker);
        picker.ImportPath = null;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(0, gateway.Imports);
    }

    [Fact]
    public async Task TheFirstImportExplainsTheFormatChangeAndAsksForThePassword()
    {
        // Subir o esquema custa a compatibilidade com versões anteriores: tem de ser dito antes.
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = true;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Contains("Versões antigas", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.Equal(1, dialogs.PasswordPrompts);
        Assert.Equal(1, gateway.Activations);
        Assert.Equal(1, gateway.Imports);
    }

    [Fact]
    public async Task CancellingAnImportCommandCancelsTheGatewayOperation()
    {
        var page = Page(out var gateway, out _, out var picker);
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        gateway.WaitForImport = true;

        var operation = page.ImportCommand.ExecuteAsync();
        await gateway.ImportStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        page.ImportCommand.Cancel();
        await operation.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, gateway.Imports);
        Assert.Contains(page.Statuses, status => status.Contains("cancelada", StringComparison.OrdinalIgnoreCase));
        Assert.False(page.ImportCommand.IsExecuting);
    }

    [Fact]
    public async Task CancellingARefreshPreservesTheLastCompleteDocumentList()
    {
        var page = Page(out var gateway, out _, out _);
        gateway.Items = [Item("anterior.pdf", DocumentAvailability.Available)];
        await page.RefreshAsync();
        gateway.Items = [Item("novo.pdf", DocumentAvailability.Available)];
        gateway.WaitForList = true;

        var refresh = page.RefreshCommand.ExecuteAsync();
        await gateway.ListStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        page.RefreshCommand.Cancel();
        await refresh.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, page.TotalCount);
        Assert.Equal("anterior.pdf", page.Items.Single().FileName);
    }

    [Fact]
    public async Task DecliningTheFormatChangeImportsNothing()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = false;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(0, gateway.Activations);
        Assert.Equal(0, gateway.Imports);
    }

    [Fact]
    public async Task CancellingThePasswordPromptImportsNothing()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = true;
        dialogs.MasterPassword = null;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(0, gateway.Activations);
        Assert.Equal(0, gateway.Imports);
    }

    [Fact]
    public async Task AFileBeyondTheLimitIsReportedWithItsSize()
    {
        var page = Page(out var gateway, out _, out var picker);
        picker.ImportPath = @"C:\sintetico\enorme.iso";
        gateway.ImportFailure = new DocumentTooLargeException("enorme.iso", 300L * 1024 * 1024);

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Contains(page.Statuses, status => status.Contains("300 MB", StringComparison.Ordinal) && status.Contains("250 MB", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheListShowsWhatEachDocumentIsAndFlagsTheBrokenOnes()
    {
        var page = Page(out var gateway, out _, out _);
        gateway.Items =
        [
            Item("contrato.pdf", DocumentAvailability.Available),
            Item("perdido.pdf", DocumentAvailability.Missing),
            Item("cortado.pdf", DocumentAvailability.Truncated)
        ];

        await page.RefreshAsync();

        Assert.Equal(3, page.Items.Count);
        Assert.True(page.HasIncompleteDocuments);
        Assert.Single(page.Items, item => item.IsUsable);
    }

    [Fact]
    public async Task SearchingAndSortingHappenWithoutAskingTheVaultAgain()
    {
        var page = Page(out var gateway, out _, out _);
        gateway.Items =
        [
            Item("recibo-agua.pdf", DocumentAvailability.Available, bytes: 100),
            Item("contrato-casa.pdf", DocumentAvailability.Available, bytes: 900),
            Item("recibo-luz.pdf", DocumentAvailability.Available, bytes: 500)
        ];
        await page.RefreshAsync();
        var reads = gateway.Listings;

        page.Search = "recibo";
        Assert.Equal(["recibo-agua.pdf", "recibo-luz.pdf"], page.Items.Select(item => item.FileName).Order());

        page.Search = "";
        page.SortIndex = (int)DocumentSort.LargestFirst;
        Assert.Equal(["contrato-casa.pdf", "recibo-luz.pdf", "recibo-agua.pdf"], page.Items.Select(item => item.FileName));

        page.SortIndex = (int)DocumentSort.NameAscending;
        Assert.Equal("contrato-casa.pdf", page.Items[0].FileName);

        Assert.Equal(reads, gateway.Listings);
    }

    [Fact]
    public async Task ExportingSaysThePlaintextLeavesTheVaultBeforeAskingWhere()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        dialogs.Confirm = true;
        picker.ExportPath = @"C:\sintetico\saida\contrato.pdf";

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Contains("em claro", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.Equal(1, picker.ExportPrompts);
        Assert.Equal(1, gateway.Exports);
    }

    [Fact]
    public async Task DecliningTheWarningNeverOpensTheDestinationDialog()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        dialogs.Confirm = false;

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal(0, picker.ExportPrompts);
        Assert.Equal(0, gateway.Exports);
    }

    [Fact]
    public async Task AnExistingDestinationIsReplacedOnlyAfterSayingSo()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        picker.ExportPath = @"C:\sintetico\saida\contrato.pdf";
        gateway.ConflictOnce = true;
        dialogs.ConfirmAnswers.Enqueue(true);      // sim, exportar em claro
        dialogs.ConfirmAnswers.Enqueue(true);      // sim, substituir

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal(2, gateway.Exports);          // a primeira recusou, a segunda com overwrite
        Assert.True(gateway.LastOverwrite);
    }

    [Fact]
    public async Task RefusingToReplaceOffersAnotherDestinationInstead()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        picker.ExportPath = @"C:\sintetico\saida\contrato.pdf";
        gateway.ConflictOnce = true;
        dialogs.ConfirmAnswers.Enqueue(true);      // sim, exportar
        dialogs.ConfirmAnswers.Enqueue(false);     // não, não substituir
        picker.NextExportPath = @"C:\sintetico\saida\contrato (1).pdf";

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal(2, picker.ExportPrompts);
        Assert.False(gateway.LastOverwrite);
        Assert.Equal(@"C:\sintetico\saida\contrato (1).pdf", gateway.LastDestination);
    }

    [Fact]
    public async Task GivingUpOnTheSecondDestinationExportsNothing()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        picker.ExportPath = @"C:\sintetico\saida\contrato.pdf";
        gateway.ConflictOnce = true;
        dialogs.ConfirmAnswers.Enqueue(true);
        dialogs.ConfirmAnswers.Enqueue(false);
        picker.NextExportPath = null;

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal(1, gateway.Exports);          // só a tentativa que deu conflito
        Assert.Contains(page.Statuses, status => status.Contains("cancelada", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMissingDocumentIsNotExportedAndSaysWhy()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Items = [Item("perdido.pdf", DocumentAvailability.Missing)];
        await page.RefreshAsync();
        page.Selected = page.Items[0];

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal(0, dialogs.Confirmations);
        Assert.Equal(0, picker.ExportPrompts);
        Assert.Contains(page.Statuses, status => status.Contains("não está neste dispositivo", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeletingAnUnlinkedDocumentAsksTheOrdinaryQuestion()
    {
        var page = Page(out var gateway, out var dialogs, out _);
        await SelectOneAsync(page, gateway);
        dialogs.Confirm = true;

        await page.DeleteCommand.ExecuteAsync(null);

        Assert.DoesNotContain("associado", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.Equal(1, gateway.Deletes);
    }

    [Fact]
    public async Task DeletingADocumentAttachedToEntriesAsksAStrongerQuestion()
    {
        var page = Page(out var gateway, out var dialogs, out _);
        gateway.Items = [Item("contrato.pdf", DocumentAvailability.Available, links: 3)];
        await page.RefreshAsync();
        page.Selected = page.Items[0];
        dialogs.Confirm = false;

        await page.DeleteCommand.ExecuteAsync(null);

        Assert.Contains("3 palavra(s)-passe", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.Contains("As palavras-passe ficam", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.Equal(0, gateway.Deletes);
    }

    [Fact]
    public async Task AFailedPhysicalCleanupIsReportedWithoutSoundingLikeAFailedDelete()
    {
        // O documento foi apagado; o ficheiro por remover resolve-se no varrimento seguinte (não dizer «não foi possível apagar»).
        var page = Page(out var gateway, out var dialogs, out _);
        await SelectOneAsync(page, gateway);
        dialogs.Confirm = true;
        gateway.CleanupFails = true;

        await page.DeleteCommand.ExecuteAsync(null);

        var status = Assert.Single(page.Statuses, entry => entry.StartsWith("✓", StringComparison.Ordinal));
        Assert.Contains("apagado", status, StringComparison.Ordinal);
        Assert.Contains("próximo desbloqueio", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpeningOutsideAlwaysWarnsAndTheWarningCannotBeTurnedOff()
    {
        var page = Page(out var gateway, out var dialogs, out _);
        await SelectOneAsync(page, gateway);
        dialogs.OpenOutsideAnswer = OpenOutsideDecision.Open;

        await page.OpenOutsideCommand.ExecuteAsync(null);
        await page.OpenOutsideCommand.ExecuteAsync(null);

        // Duas aberturas, dois avisos. Não há memória de «já disse que sim».
        Assert.Equal(2, dialogs.OpenOutsideQuestions);
        Assert.Equal(2, gateway.Opens);
    }

    [Fact]
    public async Task CancellingTheWarningOpensNothing()
    {
        var page = Page(out var gateway, out var dialogs, out _);
        await SelectOneAsync(page, gateway);
        dialogs.OpenOutsideAnswer = OpenOutsideDecision.Cancel;

        await page.OpenOutsideCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.OpenOutsideQuestions);
        Assert.Equal(0, gateway.Opens);
    }

    [Fact]
    public async Task ChoosingExportFromTheWarningGoesToTheExportFlowInstead()
    {
        // O botão do meio (exportar) é a resposta certa para quem quer o ficheiro.
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        dialogs.OpenOutsideAnswer = OpenOutsideDecision.Export;
        dialogs.Confirm = true;
        picker.ExportPath = @"C:\sintetico\saida\contrato.pdf";

        await page.OpenOutsideCommand.ExecuteAsync(null);

        Assert.Equal(0, gateway.Opens);
        Assert.Equal(1, gateway.Exports);
        Assert.Contains("em claro", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("instalador.exe")]
    [InlineData("tarefa.bat")]
    [InlineData("guiao.ps1")]
    [InlineData("pacote.msi")]
    [InlineData("atalho.lnk")]
    [InlineData("chaves.reg")]
    public async Task ADangerousTypeIsNeverHandedToTheShell(string fileName)
    {
        var page = Page(out var gateway, out var dialogs, out _);
        gateway.Items = [Item(fileName, DocumentAvailability.Available)];
        await page.RefreshAsync();
        page.Selected = page.Items[0];

        await page.OpenOutsideCommand.ExecuteAsync(null);

        Assert.Equal(0, gateway.Opens);
        Assert.Equal(0, dialogs.OpenOutsideQuestions);      // nem chega a perguntar
        Assert.Equal(1, dialogs.Informations);
        Assert.Contains("exportá-lo", dialogs.LastInformMessage!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingDocumentIsNotOpenedOutside()
    {
        var page = Page(out var gateway, out var dialogs, out _);
        gateway.Items = [Item("perdido.pdf", DocumentAvailability.Missing)];
        await page.RefreshAsync();
        page.Selected = page.Items[0];

        await page.OpenOutsideCommand.ExecuteAsync(null);

        Assert.Equal(0, dialogs.OpenOutsideQuestions);
        Assert.Equal(0, gateway.Opens);
    }

    [Fact]
    public async Task PendingTemporaryCopiesAreShownAndCanBeRetried()
    {
        // Uma cópia em claro esquecida na pen é uma coisa a saber, não a esconder.
        var page = Page(out var gateway, out var dialogs, out _);
        await SelectOneAsync(page, gateway);
        dialogs.OpenOutsideAnswer = OpenOutsideDecision.Open;
        gateway.KeepOpenings = true;

        await page.OpenOutsideCommand.ExecuteAsync(null);

        Assert.True(page.HasPendingOpenings);
        Assert.Equal(1, page.PendingOpeningCount);
        Assert.Contains("contrato.pdf", page.PendingOpeningNames, StringComparison.Ordinal);

        // Ainda em uso: não é erro, e diz-se o que fazer.
        await page.CleanTemporaryCommand.ExecuteAsync(null);
        Assert.Contains(page.Statuses, status => status.Contains("Fecha o programa", StringComparison.Ordinal));

        // O programa fechou.
        gateway.KeepOpenings = false;
        await page.CleanTemporaryCommand.ExecuteAsync(null);
        Assert.False(page.HasPendingOpenings);
        Assert.Contains(page.Statuses, status => status.Contains("Não há cópias temporárias", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EnteringThePageSweepsWhatWasLeftBehind()
    {
        var page = Page(out var gateway, out _, out _);
        await page.RefreshAsync();
        Assert.Equal(1, gateway.Sweeps);
    }

    [Fact]
    public async Task ReplacingContentAsksAndKeepsTheDocument()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        picker.ImportPath = @"C:\sintetico\novo.pdf";
        dialogs.Confirm = true;

        await page.ReplaceCommand.ExecuteAsync(null);

        Assert.Contains("ligações e o nome ficam", dialogs.LastConfirmMessage!, StringComparison.Ordinal);
        Assert.Equal(1, gateway.Replacements);
    }

    [Fact]
    public async Task DecliningTheReplacementChangesNothing()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        await SelectOneAsync(page, gateway);
        picker.ImportPath = @"C:\sintetico\novo.pdf";
        dialogs.Confirm = false;

        await page.ReplaceCommand.ExecuteAsync(null);

        Assert.Equal(0, gateway.Replacements);
    }

    internal static DocumentListItem Item(string name, DocumentAvailability availability, long bytes = 4096, int links = 0) =>
        new(new DocumentMetadata(Guid.NewGuid(), Guid.NewGuid(), name, null, "application/pdf", bytes,
            new byte[32], DocumentPolicy.ChunkCountFor(bytes), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            [.. Enumerable.Range(0, links).Select(_ => Guid.NewGuid())], 1), availability);

    private static async Task SelectOneAsync(TestPage page, FakeGateway gateway)
    {
        gateway.Items = [Item("contrato.pdf", DocumentAvailability.Available)];
        await page.RefreshAsync();
        page.Selected = page.Items[0];
    }

    /// <summary>
    /// Uma password errada é dita em diálogo, e diz também que o documento não foi guardado.
    /// </summary>
    /// <remarks>
    /// Uma linha na barra de estado, no fim de dois modais, não explicava a falha.
    /// </remarks>
    [Fact]
    public async Task AWrongMasterPasswordIsSaidInADialog()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        gateway.ActivationFailure = new VaultAuthenticationException();
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = true;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Informations);
        Assert.Contains("palavra-passe principal não está certa", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.Contains("não foi guardado", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.Equal(0, gateway.Imports);
        Assert.False(page.IsActivated);
    }

    /// <summary>Uma falha de dispositivo diz que o formato não foi atualizado.</summary>
    [Fact]
    public async Task AFailedActivationSaysTheFormatWasNotChanged()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        gateway.ActivationFailure = new IOException("sintético");
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = true;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Informations);
        Assert.Contains("atualizar o formato", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.Contains("não foi guardado", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.Equal(0, gateway.Imports);
    }

    /// <summary>
    /// O cofre bloqueado a meio da ativação é dito, e não engolido.
    /// </summary>
    /// <remarks>
    /// `VaultLockedException` não está em `IsExpected` e a ativação está fora do `RunAsync`, pelo que subia ao
    /// `catch { }` do `AsyncRelayCommand` em silêncio. O `DispatcherTimer` do bloqueio continua a bater com o modal
    /// aberto (a atividade é registada na janela principal).
    /// </remarks>
    [Fact]
    public async Task AVaultLockedDuringActivationIsSaidAndNotSwallowed()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        gateway.ActivationFailure = new VaultLockedException();
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = true;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(1, dialogs.Informations);
        Assert.Contains("bloqueado durante a operação", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.Contains("não foi guardado", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.Equal(0, gateway.Imports);
        // Não se repete a ativação nem se volta a pedir a password.
        Assert.Equal(1, gateway.Activations);
        Assert.Equal(1, dialogs.PasswordPrompts);
    }

    /// <summary>O caminho feliz não ganhou um clique.</summary>
    [Fact]
    public async Task ASuccessfulActivationShowsNoDialog()
    {
        var page = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = true;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(0, dialogs.Informations);
        Assert.Equal(1, gateway.Imports);
    }

    /// <summary>Desistir não é uma falha, e não leva aviso nenhum.</summary>
    [Fact]
    public async Task GivingUpIsNotReportedAsAFailure()
    {
        var declined = Page(out var gateway, out var dialogs, out var picker);
        gateway.Activated = false;
        picker.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs.Confirm = false;
        await declined.ImportCommand.ExecuteAsync(null);
        Assert.Equal(0, dialogs.Informations);

        var cancelled = Page(out var gateway2, out var dialogs2, out var picker2);
        gateway2.Activated = false;
        picker2.ImportPath = @"C:\sintetico\contrato.pdf";
        dialogs2.Confirm = true;
        dialogs2.MasterPassword = null;
        await cancelled.ImportCommand.ExecuteAsync(null);
        Assert.Equal(0, dialogs2.Informations);
    }

    /// <summary>Uma travessia por sessão, e não uma por visita à página.</summary>
    [Fact]
    public async Task TheOrphanSweepRunsOnceForTheSession()
    {
        var page = Page(out var gateway, out _, out _);

        page.StartOrphanSweep();
        Assert.True(await gateway.OrphanSweepStarted.WaitAsync(TimeSpan.FromSeconds(5)));

        page.StartOrphanSweep();
        page.StartOrphanSweep();
        await page.RefreshAsync();

        Assert.False(await gateway.OrphanSweepStarted.WaitAsync(TimeSpan.FromMilliseconds(250)),
            "Uma travessia do diretório por visita à página é exatamente o que isto existe para não ser.");
        Assert.Equal(1, gateway.OrphanSweeps);
    }

    /// <summary>Bloquear e voltar a abrir dá direito a um varrimento novo.</summary>
    [Fact]
    public async Task LockingAndUnlockingEarnsAFreshSweep()
    {
        var page = Page(out var gateway, out _, out _);

        page.StartOrphanSweep();
        Assert.True(await gateway.OrphanSweepStarted.WaitAsync(TimeSpan.FromSeconds(5)));

        page.Clear();
        page.StartOrphanSweep();

        Assert.True(await gateway.OrphanSweepStarted.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, gateway.OrphanSweeps);
    }

    [Fact]
    public async Task ClearingThePageCancelsItsBackgroundOrphanSweep()
    {
        var page = Page(out var gateway, out _, out _);
        gateway.WaitForOrphanSweep = true;

        page.StartOrphanSweep();
        await gateway.OrphanSweepStarted.WaitAsync(TimeSpan.FromSeconds(3));
        page.Clear();

        await gateway.OrphanSweepCanceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    /// <summary>
    /// Um varrimento que falha não diz nada e não estraga a sessão.
    /// </summary>
    /// <remarks>
    /// Arrumação falhada não é notícia (o cofre está bom; a sessão seguinte tenta de novo) e escrever na barra de
    /// estado a partir de uma thread do pool nem seria legal.
    /// </remarks>
    [Fact]
    public async Task AFailingOrphanSweepSaysNothingAndLeavesThePageUsable()
    {
        var page = Page(out var gateway, out _, out _);
        gateway.OrphanSweepFails = true;
        gateway.Items = [Item("contrato.pdf", DocumentAvailability.Available)];

        page.StartOrphanSweep();
        Assert.True(await gateway.OrphanSweepStarted.WaitAsync(TimeSpan.FromSeconds(5)));

        await page.RefreshAsync();

        Assert.Single(page.Items);
        Assert.DoesNotContain(page.Statuses, status => status.Contains("não foi possível", StringComparison.OrdinalIgnoreCase));
    }

    private static TestPage Page(out FakeGateway gateway, out FeaturePresentationTests.TestDialogs dialogs, out FakePicker picker)
    {
        gateway = new FakeGateway();
        dialogs = new FeaturePresentationTests.TestDialogs();
        picker = new FakePicker();
        return new TestPage(gateway, dialogs, picker);
    }

    /// <summary>A página com a barra de estado capturada, para se poder ler o que ela disse.</summary>
    private sealed class TestPage
    {
        private readonly List<string> _statuses = [];
        private readonly DocumentsViewModel _page;

        public TestPage(FakeGateway gateway, FeaturePresentationTests.TestDialogs dialogs, FakePicker picker) =>
            _page = new DocumentsViewModel(gateway, picker, dialogs, _statuses.Add, () => true);

        public IReadOnlyList<string> Statuses => _statuses;
        public System.Collections.ObjectModel.ObservableCollection<DocumentListItem> Items => _page.Items;
        public DocumentListItem? Selected { get => _page.Selected; set => _page.Selected = value; }
        public string Search { get => _page.Search; set => _page.Search = value; }
        public int SortIndex { get => _page.SortIndex; set => _page.SortIndex = value; }
        public bool HasIncompleteDocuments => _page.HasIncompleteDocuments;
        public bool IsActivated => _page.IsActivated;
        public int TotalCount => _page.TotalCount;
        public AsyncRelayCommand ImportCommand => _page.ImportCommand;
        public AsyncRelayCommand ExportCommand => _page.ExportCommand;
        public AsyncRelayCommand ReplaceCommand => _page.ReplaceCommand;
        public AsyncRelayCommand DeleteCommand => _page.DeleteCommand;
        public AsyncRelayCommand RefreshCommand => _page.RefreshCommand;
        public AsyncRelayCommand OpenOutsideCommand => _page.OpenOutsideCommand;
        public AsyncRelayCommand CleanTemporaryCommand => _page.CleanTemporaryCommand;
        public bool HasPendingOpenings => _page.HasPendingOpenings;
        public int PendingOpeningCount => _page.PendingOpeningCount;
        public string PendingOpeningNames => _page.PendingOpeningNames;
        public void StartOrphanSweep() => _page.StartOrphanSweep();
        public void Clear() => _page.Clear();
        public Task RefreshAsync() => _page.RefreshAsync();
    }

    internal sealed class FakePicker : IDocumentFilePicker
    {
        public string? ImportPath;
        public string? ExportPath;
        public string? NextExportPath;
        public int ExportPrompts;

        public string? PickToImport(string title) => ImportPath;

        public string? PickExportDestination(string suggestedName)
        {
            ExportPrompts++;
            return ExportPrompts == 1 ? ExportPath : NextExportPath;
        }
    }

    internal sealed class FakeGateway : IDocumentGateway
    {
        public bool Activated = true;
        public bool WaitForList;
        public TaskCompletionSource ListStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<DocumentListItem> Items = [];
        public int Listings, Imports, Exports, Deletes, Replacements, Activations;
        public bool ConflictOnce;
        public bool CleanupFails;
        public bool LastOverwrite;
        public string? LastDestination;
        public Exception? ImportFailure;
        public bool WaitForImport;
        public TaskCompletionSource ImportStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Exception? UpdateFailure = null;
        public DocumentMetadata? LastUpdate;
        public Task<DocumentMetadata> UpdateAsync(DocumentMetadata document, CancellationToken cancellationToken = default)
        {
            LastUpdate = document;
            return UpdateFailure is null ? Task.FromResult(document) : Task.FromException<DocumentMetadata>(UpdateFailure);
        }
        /// <summary>Como o cofre verdadeiro: o progresso chega da thread de trabalho da sessão, não da interface.</summary>
        public bool ProgressFromWorkerThread;
        private Task ReportFromWorkerAsync(IProgress<long>? progress) => ProgressFromWorkerThread && progress is not null ? Task.Run(() => progress.Report(4096)) : Task.CompletedTask;

        public bool IsActivated => Activated;
        public Guid? LastEntryId;
        public TaskCompletionSource<DocumentMetadata>? PendingAttachmentImport;
        public TaskCompletionSource AttachmentImportStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<DocumentListItem>>? PendingList;
        public TaskCompletionSource EntryListStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<IReadOnlyList<DocumentListItem>> ListForEntryAsync(Guid entryId, CancellationToken cancellationToken = default)
        {
            EntryListStarted.TrySetResult();
            return (await (PendingList?.Task ?? ListAsync(cancellationToken))).Where(item => item.Document.Links.Contains(entryId)).ToArray();
        }
        public async Task<DocumentMetadata> ImportForEntryAsync(Guid entryId, string path, IProgress<long>? progress, CancellationToken cancellationToken = default)
        {
            LastEntryId = entryId;
            progress?.Report(4096);
            AttachmentImportStarted.TrySetResult();
            if (PendingAttachmentImport is not null) await PendingAttachmentImport.Task.WaitAsync(cancellationToken);
            var document = (await ImportAsync(path, progress, cancellationToken)) with { LinkedEntryIds = [entryId] };
            Items = [.. Items, new(document, DocumentAvailability.Available)];
            return document;
        }
        public Task<DocumentMetadata> LinkToEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default) =>
            UpdateLinks(document, document.Links.Append(entryId).Distinct().ToArray());
        public Task<DocumentMetadata> UnlinkFromEntryAsync(DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default) =>
            UpdateLinks(document, document.Links.Where(id => id != entryId).ToArray());
        private Task<DocumentMetadata> UpdateLinks(DocumentMetadata document, IReadOnlyList<Guid> links)
        {
            if (Items.Single(item => item.DocumentId == document.DocumentId).Document.Revision != document.Revision)
                throw new VaultConcurrencyException();
            var updated = document with { LinkedEntryIds = links, Revision = document.Revision + 1 };
            Items = Items.Select(item => item.DocumentId == document.DocumentId ? item with { Document = updated } : item).ToArray();
            return Task.FromResult(updated);
        }

        /// <summary>O que a ativação lança, se lançar. A ativação verdadeira falha de três maneiras.</summary>
        public Exception? ActivationFailure;
        public Task ActivateAsync(string masterPassword, CancellationToken cancellationToken = default)
        {
            Activations++;
            if (ActivationFailure is not null) return Task.FromException(ActivationFailure);
            Activated = true;
            return Task.CompletedTask;
        }

        public async Task<IReadOnlyList<DocumentListItem>> ListAsync(CancellationToken cancellationToken = default)
        {
            Listings++;
            if (WaitForList)
            {
                ListStarted.TrySetResult();
                await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
            }
            return PendingList is null ? Items : await PendingList.Task;
        }

        public async Task<DocumentMetadata> ImportAsync(string path, IProgress<long>? progress, CancellationToken cancellationToken = default)
        {
            Imports++;
            if (ImportFailure is not null) throw ImportFailure;
            if (WaitForImport)
            {
                ImportStarted.TrySetResult();
                await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
            }
            await ReportFromWorkerAsync(progress);
            return Item(System.IO.Path.GetFileName(path), DocumentAvailability.Available).Document;
        }

        public async Task<DocumentMetadata> ReplaceAsync(DocumentMetadata document, string path, IProgress<long>? progress, CancellationToken cancellationToken = default)
        {
            Replacements++; await ReportFromWorkerAsync(progress); return document with { ContentId = Guid.NewGuid() };
        }

        public async Task ExportAsync(DocumentMetadata document, string destination, bool overwrite, IProgress<long>? progress, CancellationToken cancellationToken = default)
        {
            Exports++; LastOverwrite = overwrite; LastDestination = destination;
            if (ConflictOnce && !overwrite) { ConflictOnce = false; throw new DocumentExportConflictException(destination); }
            await ReportFromWorkerAsync(progress);
        }

        public Task ReadContentAsync(DocumentMetadata document, System.IO.Stream destination, IProgress<long>? progress, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public int Opens;
        public int Sweeps;
        public string? LastOpened;
        public List<PocketVault.Application.Documents.TemporaryOpening> Openings = [];

        public Task<PocketVault.Application.Documents.TemporaryOpening> OpenOutsideAsync(DocumentMetadata document, CancellationToken cancellationToken = default)
        {
            Opens++; LastOpened = document.FileName;
            var opening = new PocketVault.Application.Documents.TemporaryOpening(Guid.NewGuid(), document.FileName, @"C:sintetico.open \" + document.FileName, DateTimeOffset.UtcNow);
            Openings.Add(opening);
            return Task.FromResult(opening);
        }

        public IReadOnlyList<PocketVault.Application.Documents.TemporaryOpening> PendingOpenings => Openings;

        public PocketVault.Application.Documents.TemporaryOpenSweep SweepTemporaryOpenings()
        {
            Sweeps++;
            var removed = Openings.Count;
            if (!KeepOpenings) Openings.Clear();
            return new PocketVault.Application.Documents.TemporaryOpenSweep(KeepOpenings ? 0 : removed, KeepOpenings ? Openings.Count : 0);
        }

        public int OrphanSweeps;
        public bool OrphanSweepFails;
        public bool WaitForOrphanSweep;
        public readonly System.Threading.SemaphoreSlim OrphanSweepStarted = new(0);
        public TaskCompletionSource OrphanSweepCanceled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<PocketVault.Core.Documents.DocumentSweepReport> SweepOrphansAsync(CancellationToken cancellationToken = default)
        {
            System.Threading.Interlocked.Increment(ref OrphanSweeps);
            OrphanSweepStarted.Release();
            if (OrphanSweepFails) throw new IOException("sintético");
            if (WaitForOrphanSweep)
            {
                try { await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    OrphanSweepCanceled.TrySetResult();
                    throw;
                }
            }
            return PocketVault.Core.Documents.DocumentSweepReport.Empty;
        }

        public bool KeepOpenings;

        public Task<DocumentDeletion> DeleteAsync(DocumentMetadata document, CancellationToken cancellationToken = default)
        {
            Deletes++;
            Items = [];
            return Task.FromResult(new DocumentDeletion(document.DocumentId, document.ContentId, !CleanupFails, false));
        }
    }
}
