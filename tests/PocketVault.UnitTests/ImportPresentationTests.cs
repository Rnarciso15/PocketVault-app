// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// Drives the import page through a faked file picker. Every export written here is
/// synthetic and every host uses the reserved .invalid domain.
/// </summary>
public sealed class ImportPresentationTests : IDisposable
{
    private const string GoogleHeader = "name,url,username,password,note";
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ImportCannotStartWithoutAChosenFile()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        Assert.False(fixture.Shell.ImportPage.HasFile);
        Assert.False(fixture.Shell.ImportPage.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task ACancelledPickerLeavesTheSelectionAlone()
    {
        await using var fixture = new PresentationFixture();
        fixture.Picker.NextPath = null;

        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        Assert.Equal(1, fixture.Picker.Calls);
        Assert.False(fixture.Shell.ImportPage.HasFile);
        Assert.Null(fixture.Shell.ImportPage.SelectedFileName);
    }

    [Fact]
    public async Task OnlyTheFileNameIsExposedNeverTheDirectory()
    {
        await using var fixture = new PresentationFixture();
        var path = WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,");
        fixture.Picker.NextPath = path;

        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        Assert.Equal("export.csv", fixture.Shell.ImportPage.SelectedFileName);
        // A full path can carry the user's real name and tends to end up in screenshots.
        var directory = Path.GetDirectoryName(path)!;
        Assert.DoesNotContain(directory, fixture.Shell.ImportPage.SelectedFileName);
    }

    /// <summary>
    /// «Importar passwords» só corre a partir do passo Confirmar, e não pergunta outra vez: o passo é a
    /// confirmação. Antes dele não há backup nem escrita.
    /// </summary>
    [Fact]
    public async Task TheImportRunsOnlyFromTheConfirmStepAndAsksNoSecondQuestion()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;
        fixture.Picker.NextPath = WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,");
        page.ChooseFileCommand.Execute(null);

        Assert.False(page.ImportCommand.CanExecute(null));
        await page.ImportCommand.ExecuteAsync();
        page.ContinueCommand.Execute(null);
        Assert.Equal(ImportStep.File, page.Step);
        Assert.False(page.ImportCommand.CanExecute(null));
        await page.ImportCommand.ExecuteAsync();
        Assert.Equal(0, fixture.Backups.Creates);
        Assert.Equal(before, fixture.Vault.Items.Count);

        page.ContinueCommand.Execute(null);
        Assert.True(page.ImportCommand.CanExecute(null));
        await page.ImportCommand.ExecuteAsync();

        Assert.Equal(0, fixture.Dialogs.Confirmations);
        Assert.Equal(1, fixture.Backups.Creates);
        Assert.Equal(before + 1, fixture.Vault.Items.Count);
    }

    [Fact]
    public async Task GoingBackFromTheConfirmStepWritesNothingAndTakesNoBackup()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;
        fixture.Picker.NextPath = WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,");
        page.ChooseFileCommand.Execute(null);
        page.ContinueCommand.Execute(null);
        page.ContinueCommand.Execute(null);
        Assert.Equal(ImportStep.Confirm, page.Step);

        page.BackCommand.Execute(null);

        Assert.False(page.ImportCommand.CanExecute(null));
        Assert.Equal(0, fixture.Backups.Creates);
        Assert.Equal(before, fixture.Vault.Items.Count);
        Assert.False(page.HasResult);
    }

    [Fact]
    public async Task AFailingPreImportBackupAbortsBeforeAnythingIsWritten()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var before = fixture.Vault.Items.Count;
        fixture.Picker.NextPath = WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        fixture.Backups.FailCreate = true;

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.Equal(1, fixture.Backups.Creates);
        Assert.Equal(before, fixture.Vault.Items.Count);
        Assert.True(fixture.Shell.ImportPage.HasLoadError);
        Assert.False(fixture.Shell.ImportPage.HasResult);
    }

    [Fact]
    public async Task AGoodImportWritesTheEntriesAndSummarisesWhatHappened()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var before = fixture.Vault.Items.Count;
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-a,",
            "Conta B,https://b.example.invalid,user.b,synthetic-b,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.Equal(1, fixture.Backups.Creates);
        Assert.Equal(before + 2, fixture.Vault.Items.Count);
        Assert.Contains("mportadas 2", fixture.Shell.ImportPage.ResultSummary);
        Assert.False(fixture.Shell.ImportPage.IsImporting);
        Assert.False(fixture.Shell.ImportPage.HasLoadError);
    }

    [Fact]
    public async Task AnUnrecognisedFileReportsAnErrorWithoutNamingItsContent()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var path = Path.Combine(NewDirectory(), "export.csv");
        File.WriteAllText(path, "coluna1,coluna2\nsynthetic-secret,b\n", new UTF8Encoding(false));
        fixture.Picker.NextPath = path;
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.True(fixture.Shell.ImportPage.HasLoadError);
        Assert.DoesNotContain("synthetic-secret", fixture.Shell.ImportPage.LoadError);
    }

    [Fact]
    public async Task ARejectedRowIsListedByLineWithoutItsValue()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var huge = new string('p', 5000);
        fixture.Picker.NextPath = WriteCsv(
            "Boa,https://a.example.invalid,user.a,synthetic-a,",
            $"Ma,https://b.example.invalid,user.b,{huge},");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.True(fixture.Shell.ImportPage.HasRejections);
        var listed = Assert.Single(fixture.Shell.ImportPage.Rejections);
        Assert.Contains("Linha 3", listed);
        Assert.DoesNotContain(huge, listed);
        Assert.DoesNotContain("ppppp", listed);
    }

    [Fact]
    public async Task ClearEmptiesTheSelectionTheSummaryAndTheRejections()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        fixture.Shell.ImportPage.Clear();

        Assert.False(fixture.Shell.ImportPage.HasFile);
        Assert.Null(fixture.Shell.ImportPage.SelectedFileName);
        Assert.False(fixture.Shell.ImportPage.HasResult);
        Assert.False(fixture.Shell.ImportPage.HasRejections);
        Assert.False(fixture.Shell.ImportPage.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task NavigatingToTheImportPageShowsItAndNothingElse()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        await fixture.Shell.NavigateAsync("Importar");

        Assert.True(fixture.Shell.ShowImportPage);
        Assert.True(fixture.Shell.ImportSelected);
        Assert.False(fixture.Shell.ShowBackupPage);
        Assert.False(fixture.Shell.ShowFavoritesPage);
        Assert.Equal("Importar palavras-passe", fixture.Shell.SectionTitle);
    }

    [Fact]
    public async Task TheCountersMatchTheReportAndTheTotalCountsWhatWasSkipped()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        // A terceira linha repete o par (host, utilizador) da primeira, portanto é saltada.
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-a,",
            "Conta B,https://b.example.invalid,user.b,synthetic-b,",
            "Conta A outra vez,https://a.example.invalid,user.a,synthetic-c,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.Equal(2, fixture.Shell.ImportPage.Imported);
        Assert.Equal(1, fixture.Shell.ImportPage.SkippedDuplicates);
        // O total é o que a página mostra como "Total no ficheiro": nada é lido duas vezes.
        Assert.Equal(3, fixture.Shell.ImportPage.TotalInFile);
        Assert.True(fixture.Shell.ImportPage.ResultSucceeded);
    }

    [Fact]
    public async Task ADroppedCsvIsAcceptedWithoutGoingThroughThePicker()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        fixture.Shell.ImportPage.AcceptDroppedFiles([WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,")]);

        Assert.True(fixture.Shell.ImportPage.HasFile);
        Assert.Equal("export.csv", fixture.Shell.ImportPage.SelectedFileName);
        Assert.Equal(0, fixture.Picker.Calls);
        Assert.False(fixture.Shell.ImportPage.HasLoadError);
    }

    [Fact]
    public async Task DroppingSomethingThatIsNotACsvSaysSoInsteadOfIgnoringIt()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var path = Path.Combine(NewDirectory(), "notas.txt");
        File.WriteAllText(path, "synthetic-secret\n", new UTF8Encoding(false));

        fixture.Shell.ImportPage.AcceptDroppedFiles([path]);

        Assert.False(fixture.Shell.ImportPage.HasFile);
        Assert.True(fixture.Shell.ImportPage.HasLoadError);
        Assert.DoesNotContain("synthetic-secret", fixture.Shell.ImportPage.LoadError);
        Assert.DoesNotContain(path, fixture.Shell.ImportPage.LoadError);
    }

    [Fact]
    public async Task DroppingSeveralFilesIsRefusedRatherThanChoosingOne()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();

        fixture.Shell.ImportPage.AcceptDroppedFiles([
            WriteCsv("Conta A,https://a.example.invalid,user.a,synthetic-a,"),
            WriteCsv("Conta B,https://b.example.invalid,user.b,synthetic-b,")]);

        Assert.False(fixture.Shell.ImportPage.HasFile);
        Assert.True(fixture.Shell.ImportPage.HasLoadError);
    }

    [Fact]
    public async Task ChoosingANewFileClearsTheCountersOfThePreviousImport()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv("Conta A,https://a.example.invalid,user.a,synthetic-a,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);
        Assert.Equal(1, fixture.Shell.ImportPage.Imported);

        // Um resultado antigo ao lado de um ficheiro novo lê-se como sendo desse ficheiro.
        fixture.Shell.ImportPage.AcceptDroppedFiles([WriteCsv("Conta B,https://b.example.invalid,user.b,synthetic-b,")]);

        Assert.Equal(0, fixture.Shell.ImportPage.Imported);
        Assert.Equal(0, fixture.Shell.ImportPage.SkippedDuplicates);
        Assert.Equal(0, fixture.Shell.ImportPage.TotalInFile);
        Assert.False(fixture.Shell.ImportPage.ResultSucceeded);
        Assert.False(fixture.Shell.ImportPage.HasResult);
    }

    [Fact]
    public async Task ASkippedDuplicateIsNamedByHostAndUserAndNeverByPassword()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-first,",
            "Conta A outra vez,https://a.example.invalid/entrar,user.a,synthetic-second,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.True(fixture.Shell.ImportPage.HasConflicts);
        var listed = Assert.Single(fixture.Shell.ImportPage.Conflicts).Label;
        Assert.Contains("Linha 3", listed);
        Assert.Contains("a.example.invalid", listed);
        Assert.Contains("user.a", listed);
        // A escolha entre as duas passwords é o que o utilizador tem de poder conferir; a
        // password em si nunca sai daqui.
        Assert.DoesNotContain("synthetic-first", listed);
        Assert.DoesNotContain("synthetic-second", listed);
    }

    [Fact]
    public async Task TheCountOfDuplicatesIsTheListItself()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-a,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-b,",
            "Conta B,https://b.example.invalid,user.b,synthetic-c,",
            "Conta B bis,https://b.example.invalid,user.b,synthetic-d,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.Equal(2, fixture.Shell.ImportPage.SkippedDuplicates);
        Assert.Equal(2, fixture.Shell.ImportPage.Conflicts.Count);
    }

    [Fact]
    public async Task ARowWithNoResolvableHostIsNeverCountedAsADuplicate()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        // Sem host não há chave, e a política é que uma importação nunca descarta nada.
        fixture.Picker.NextPath = WriteCsv(
            "Sem URL,,orfao,synthetic-a,",
            "Sem URL outra vez,,orfao,synthetic-b,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);

        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.Equal(2, fixture.Shell.ImportPage.Imported);
        Assert.False(fixture.Shell.ImportPage.HasConflicts);
    }

    [Fact]
    public async Task ClearingEmptiesTheDuplicatesAsWellAsTheRejections()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-a,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-b,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);
        Assert.True(fixture.Shell.ImportPage.HasConflicts);

        fixture.Shell.ImportPage.Clear();

        Assert.False(fixture.Shell.ImportPage.HasConflicts);
        Assert.Empty(fixture.Shell.ImportPage.Conflicts);
    }

    [Fact]
    public async Task OnlyTheMarkedConflictsGetTheFilesPassword()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-old-a,",
            "Conta B,https://b.example.invalid,user.b,synthetic-old-b,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-new-a,",
            "Conta B bis,https://b.example.invalid,user.b,synthetic-new-b,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);
        Assert.Equal(2, fixture.Shell.ImportPage.Conflicts.Count);

        // Só a de a.example.invalid é marcada.
        fixture.Shell.ImportPage.Conflicts.Single(item => item.Host == "a.example.invalid").IsSelected = true;
        fixture.Dialogs.Confirm = true;
        await fixture.Shell.ImportPage.ResolveConflictsCommand.ExecuteAsync();

        Assert.Equal("synthetic-new-a", fixture.Vault.Items.Single(entry => entry.Username == "user.a").Password);
        // A que não foi marcada fica exatamente como estava.
        Assert.Equal("synthetic-old-b", fixture.Vault.Items.Single(entry => entry.Username == "user.b").Password);
        // A linha resolvida sai da lista; a outra continua disponível.
        var remaining = Assert.Single(fixture.Shell.ImportPage.Conflicts);
        Assert.Equal("b.example.invalid", remaining.Host);
    }

    [Fact]
    public async Task NothingHappensUntilSomethingIsMarked()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-old,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-new,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);

        Assert.False(fixture.Shell.ImportPage.ResolveConflictsCommand.CanExecute(null));
        fixture.Shell.ImportPage.Conflicts[0].IsSelected = true;
        Assert.True(fixture.Shell.ImportPage.ResolveConflictsCommand.CanExecute(null));
    }

    [Fact]
    public async Task AConflictWhoseFileIsGoneSaysSoInsteadOfFailingQuietly()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var path = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-old,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-new,");
        fixture.Picker.NextPath = path;
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);
        fixture.Shell.ImportPage.Conflicts[0].IsSelected = true;

        // A própria página manda apagar o CSV depois de importar, portanto este é o caminho
        // provável, não um caso de laboratório.
        File.Delete(path);
        fixture.Dialogs.Confirm = true;
        await fixture.Shell.ImportPage.ResolveConflictsCommand.ExecuteAsync();

        Assert.True(fixture.Shell.ImportPage.HasLoadError);
        Assert.Contains("já não está onde estava", fixture.Shell.ImportPage.LoadError);
        Assert.Equal("synthetic-old", fixture.Vault.Items.Single(entry => entry.Username == "user.a").Password);
    }

    [Fact]
    public async Task ARowThatAlreadyMatchesIsCountedButNotRewritten()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-same,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-same,");
        fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
        await ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage);
        var before = fixture.Vault.Items.Single(entry => entry.Username == "user.a").Revision;
        fixture.Shell.ImportPage.Conflicts[0].IsSelected = true;

        fixture.Dialogs.Confirm = true;
        await fixture.Shell.ImportPage.ResolveConflictsCommand.ExecuteAsync();

        // Gravar uma password igual queimava uma revisão e dizia que algo mudou quando nada
        // mudou.
        Assert.Equal(before, fixture.Vault.Items.Single(entry => entry.Username == "user.a").Revision);
        Assert.Contains("já tinham a mesma palavra-passe", fixture.Shell.ImportPage.ResultSummary);
    }

    private string NewDirectory()
    {
        var directory = Path.Combine(_directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private string WriteCsv(params string[] rows)
    {
        var path = Path.Combine(NewDirectory(), "export.csv");
        File.WriteAllText(path, string.Join("\n", [GoogleHeader, .. rows]) + "\n", new UTF8Encoding(false));
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) TestDirectory.Delete(_directory);
    }
}
