// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using System.Windows;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.App.Views;

using Button = System.Windows.Controls.Button;
using RadioButton = System.Windows.Controls.RadioButton;
using Size = System.Windows.Size;

namespace PocketVault.UnitTests;

/// <summary>
/// Importar depois do redesenho: Origem → Ficheiro → Confirmar → Resultado por cima do mesmo
/// importador. Só exportações sintéticas, com hosts no domínio reservado .invalid.
/// </summary>
public sealed class ImportPageTests : IDisposable
{
    private const string GoogleHeader = "name,url,username,password,note";
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task TheStepsGoForwardAndBackAndOnlyContinueWithAFile()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;

        Assert.Equal(ImportStep.Origin, page.Step);
        Assert.False(page.BackCommand.CanExecute(null));
        Assert.Equal(new[] { true, false, false, false }, page.Steps.Select(step => step.IsCurrent));

        page.ContinueCommand.Execute(null);
        Assert.Equal(ImportStep.File, page.Step);
        Assert.True(page.Steps[0].IsDone);
        Assert.Equal("Passo 2 de 4: Ficheiro, atual", page.Steps[1].AccessibleName);
        Assert.False(page.ContinueCommand.CanExecute(null));

        fixture.Picker.NextPath = WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,");
        page.ChooseFileCommand.Execute(null);
        Assert.True(page.ContinueCommand.CanExecute(null));
        page.ContinueCommand.Execute(null);
        Assert.Equal(ImportStep.Confirm, page.Step);
        Assert.True(page.ShowFooter);

        page.BackCommand.Execute(null);
        Assert.Equal(ImportStep.File, page.Step);
        Assert.True(page.HasFile);
        page.BackCommand.Execute(null);
        Assert.Equal(ImportStep.Origin, page.Step);
    }

    /// <summary>A origem só troca as instruções: um CSV da Apple importa com «Google» escolhido.</summary>
    [Fact]
    public async Task TheSourceOnlyChangesTheInstructionsNotTheImporter()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var google = page.SourceInstructions;

        page.IsAppleSource = true;
        Assert.Equal(ImportSource.Apple, page.Source);
        Assert.False(page.IsGoogleSource);
        Assert.NotEqual(google, page.SourceInstructions);

        page.IsGoogleSource = true;
        var path = Path.Combine(NewDirectory(), "apple.csv");
        File.WriteAllText(path, "Title,URL,Username,Password,Notes,OTPAuth\nConta,https://a.example.invalid,user.a,synthetic-a,,\n", new UTF8Encoding(false));
        await ImportAsync(fixture, path);

        Assert.Equal(ImportStep.Result, page.Step);
        Assert.Equal(1, page.Imported);
    }

    [Fact]
    public async Task AnUnrecognisedFormatGoesBackToTheFileStepWithTheErrorAndNoSecret()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var path = Path.Combine(NewDirectory(), "export.csv");
        File.WriteAllText(path, "coluna1,coluna2\nsynthetic-secret,b\n", new UTF8Encoding(false));

        await ImportAsync(fixture, path);

        var page = fixture.Shell.ImportPage;
        Assert.Equal(ImportStep.File, page.Step);
        Assert.True(page.HasLoadError);
        Assert.DoesNotContain("synthetic-secret", page.LoadError);
        Assert.DoesNotContain(_directory, page.LoadError);
        Assert.False(page.HasResult);

        // Continuar limpa o aviso antigo; o ficheiro fica escolhido para tentar outro.
        page.ContinueCommand.Execute(null);
        Assert.False(page.HasLoadError);
    }

    [Fact]
    public async Task AnEmptyFileIsRefusedAsUnrecognisedAndAHeaderOnlyFileImportsNothing()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;
        var empty = Path.Combine(NewDirectory(), "export.csv");
        File.WriteAllBytes(empty, []);

        await ImportAsync(fixture, empty);
        Assert.Equal(ImportStep.File, page.Step);
        Assert.True(page.HasLoadError);

        await ImportAsync(fixture, WriteCsv());
        Assert.Equal(ImportStep.Result, page.Step);
        Assert.Equal("0 passwords importadas", page.ResultTitle);
        Assert.StartsWith("de 0 linhas", page.ResultDetail);
        Assert.Equal(before, fixture.Vault.Items.Count);
    }

    [Fact]
    public async Task DuplicatesAreListedCountedAndReplacedOnlyWhenMarked()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;

        await ImportAsync(fixture, WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-old-a,",
            "Conta B,https://b.example.invalid,user.b,synthetic-old-b,",
            "Conta A bis,https://a.example.invalid,user.a,synthetic-new-a,",
            "Conta B bis,https://b.example.invalid,user.b,synthetic-new-b,"));

        Assert.Equal(ImportStep.Result, page.Step);
        Assert.Equal("2 passwords importadas", page.ResultTitle);
        Assert.Contains("2 repetidas saltadas", page.ResultDetail);
        Assert.Equal("Repetidas (2)", page.ConflictsHeading);
        Assert.Equal("Substituir as marcadas (0)", page.ResolveLabel);
        Assert.All(page.Conflicts, item => Assert.DoesNotContain("synthetic", item.Label));

        var labels = new List<string>();
        page.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ImportViewModel.ResolveLabel)) labels.Add(page.ResolveLabel); };
        page.Conflicts.Single(item => item.Host == "a.example.invalid").IsSelected = true;
        Assert.Contains("Substituir as marcadas (1)", labels);

        fixture.Dialogs.Confirm = true;
        await page.ResolveConflictsCommand.ExecuteAsync();

        Assert.Equal("synthetic-new-a", fixture.Vault.Items.Single(entry => entry.Username == "user.a").Password);
        Assert.Equal("synthetic-old-b", fixture.Vault.Items.Single(entry => entry.Username == "user.b").Password);
        Assert.Equal("Repetidas (1)", page.ConflictsHeading);
        Assert.Equal(ImportStep.Result, page.Step);
    }

    [Fact]
    public async Task RejectedLinesAreCountedAndStartFolded()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var huge = new string('p', 5000);

        await ImportAsync(fixture, WriteCsv(
            "Boa,https://a.example.invalid,user.a,synthetic-a,",
            $"Ma,https://b.example.invalid,user.b,{huge},"));

        Assert.Equal(1, page.RejectedCount);
        Assert.Equal("Linhas não importadas (1)", page.RejectionsHeading);
        Assert.Contains("1 não importada", page.ResultDetail);
        Assert.False(page.IsRejectionsExpanded);
        Assert.All(page.Rejections, line => Assert.DoesNotContain("ppppp", line));

        page.IsRejectionsExpanded = true;
        page.StartOverCommand.Execute(null);
        Assert.Equal(ImportStep.Origin, page.Step);
        Assert.False(page.HasFile);
        Assert.False(page.HasResult);
        Assert.False(page.IsRejectionsExpanded);
        Assert.Equal(0, page.RejectedCount);
    }

    [Fact]
    public async Task ALargeFileImportsCompletely()
    {
        const int rows = 5000;
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;

        await ImportAsync(fixture, WriteCsv([.. Enumerable.Range(0, rows).Select(index => $"Conta {index},https://h{index}.example.invalid,user.{index},synthetic-{index},")]));

        Assert.Equal(ImportStep.Result, page.Step);
        Assert.True(page.ResultSucceeded);
        Assert.Equal(rows, page.Imported);
        Assert.Equal($"de {rows} linhas · 0 repetidas saltadas · 0 não importadas", page.ResultDetail);
        Assert.Equal(before + rows, fixture.Vault.Items.Count);
        Assert.False(page.IsImporting);
        Assert.Equal(0, page.ProgressText.Length);
    }

    /// <summary>
    /// Cancelar depois de algumas entradas guardadas: a página diz «Importação cancelada», com o número
    /// real das que entraram, e nunca um sucesso. As que entraram ficam; nenhuma linha a mais é lida.
    /// </summary>
    [Fact]
    public async Task CancellingAfterSomeEntriesShowsACancelledPartialResult()
    {
        const int rows = 1000;
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;
        // Pelo mesmo comando do botão «Cancelar importação», com 237 entradas já guardadas.
        fixture.Vault.AfterEachImportedEntry = count => { if (count == 237) page.CancelCommand.Execute(null); };

        await ImportAsync(fixture, WriteCsv([.. Enumerable.Range(0, rows).Select(index => $"Conta {index},https://h{index}.example.invalid,user.{index},synthetic-{index},")]));

        Assert.Equal(ImportOutcome.Cancelled, page.Outcome);
        Assert.False(page.ResultSucceeded);
        Assert.Equal(ImportStep.Result, page.Step);
        Assert.Equal(237, page.Imported);
        Assert.Equal(237, page.TotalInFile);
        Assert.Equal(before + 237, fixture.Vault.Items.Count);
        Assert.Equal("Importação cancelada", page.ResultTitle);
        Assert.StartsWith("Foram importadas 237 passwords antes do cancelamento. Essas ficam no cofre.", page.ResultDetail);
        Assert.Contains("237 linhas lidas", page.ResultDetail);
        Assert.DoesNotContain("passwords importadas", page.ResultTitle);
        Assert.StartsWith("Importação cancelada.", page.ResultSummary);
        // O aviso breve também não pode parecer um sucesso.
        Assert.Equal(ToastKind.Warning, ToastClassifier.Classify(page.ResultSummary)!.Kind);
        Assert.False(page.HasLoadError);
        Assert.False(page.IsImporting);
        Assert.True(page.StartOverCommand.CanExecute(null));
    }

    [Fact]
    public async Task CancellingBeforeTheFirstRowSaysNothingWasImported()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;
        fixture.Vault.BeforeWrite = () => page.CancelCommand.Execute(null);

        await ImportAsync(fixture, WriteCsv([.. Enumerable.Range(0, 50).Select(index => $"Conta {index},https://h{index}.example.invalid,user.{index},synthetic-{index},")]));

        Assert.Equal(ImportOutcome.Cancelled, page.Outcome);
        Assert.Equal(0, page.Imported);
        Assert.Equal(before, fixture.Vault.Items.Count);
        Assert.Equal("Importação cancelada", page.ResultTitle);
        Assert.StartsWith("Nenhuma password foi importada.", page.ResultDetail);
    }

    /// <summary>Cancelado durante o backup antes da escrita: um cancelamento, não «falhou por uma razão inesperada».</summary>
    [Fact]
    public async Task CancellingDuringThePreImportBackupIsACancellationNotAFailure()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;
        fixture.Backups.DuringCreate = () => page.CancelCommand.Execute(null);

        await ImportAsync(fixture, WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,"));

        Assert.Equal(ImportOutcome.Cancelled, page.Outcome);
        Assert.False(page.HasLoadError);
        Assert.Equal(before, fixture.Vault.Items.Count);
        Assert.Equal(ImportStep.Result, page.Step);
        Assert.Equal("Importação cancelada", page.ResultTitle);
        Assert.Equal("Importação cancelada. Nenhuma password foi importada.", page.ResultSummary);
    }

    [Fact]
    public async Task ClearingImportPageDuringBackupDoesNotTurnCancellationIntoAFailure()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        fixture.Backups.DuringCreate = page.Clear;

        await ImportAsync(fixture, WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,"));

        Assert.False(page.HasLoadError);
        Assert.False(page.HasResult);
        Assert.False(page.HasFile);
        Assert.False(page.IsImporting);
    }

    [Fact]
    public async Task ACompletedImportAndARealErrorKeepTheirOwnOutcomes()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;

        await ImportAsync(fixture, WriteCsv("Conta,https://a.example.invalid,user.a,synthetic-a,"));
        Assert.Equal(ImportOutcome.Completed, page.Outcome);
        Assert.True(page.ResultSucceeded);
        Assert.Equal("1 password importada", page.ResultTitle);

        page.StartOverCommand.Execute(null);
        fixture.Backups.FailCreate = true;
        await ImportAsync(fixture, WriteCsv("Conta B,https://b.example.invalid,user.b,synthetic-b,"));
        Assert.Equal(ImportOutcome.Failed, page.Outcome);
        Assert.True(page.HasLoadError);
        Assert.False(page.HasResult);
        Assert.Equal(ImportStep.File, page.Step);
    }

    [Fact]
    public async Task LeavingThePageStartsTheWizardOver()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        page.IsAppleSource = true;
        page.ContinueCommand.Execute(null);

        page.Clear();

        Assert.Equal(ImportStep.Origin, page.Step);
        Assert.True(page.IsGoogleSource);
    }

    [Fact]
    public void EveryStepRendersAtEverySizeAndTheFooterFollowsTheStep()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Importar"));
                var content = (FrameworkElement)window.Content;
                var page = fixture.Shell.ImportPage;
                Assert.False(fixture.Shell.ShowShellHeader);
                var view = BackupsPageTests.Descendants(content).OfType<ImportView>().Single();
                Button Find(string name) => (Button)view.FindName(name);

                BackupsPageTests.RenderEverywhere(content, "Importar-origem");
                Layout(content);
                Assert.False(Shown(Find("BackButton"), view));
                Assert.True(Shown(Find("ContinueButton"), view));
                Assert.True(((RadioButton)view.FindName("GoogleSource")).IsChecked);
                Assert.True(((RadioButton)view.FindName("AppleSource")).IsTabStop);

                page.ContinueCommand.Execute(null);
                BackupsPageTests.RenderEverywhere(content, "Importar-ficheiro");
                Layout(content);
                Assert.True(Shown(Find("ChooseFileButton"), view));
                Assert.True(Shown(Find("BackButton"), view));
                Assert.False(Find("ContinueButton").IsEnabled);

                fixture.Picker.NextPath = WriteCsv(
                    "Conta A,https://a.example.invalid,user.a,synthetic-a,",
                    "Conta A bis,https://a.example.invalid,user.a,synthetic-b,",
                    $"Ma,https://b.example.invalid,user.b,{new string('p', 5000)},");
                page.ChooseFileCommand.Execute(null);
                BackupsPageTests.RenderEverywhere(content, "Importar-ficheiro-escolhido");
                page.ContinueCommand.Execute(null);
                BackupsPageTests.RenderEverywhere(content, "Importar-confirmar");
                Layout(content);
                Assert.True(Shown(Find("ImportButton"), view));
                Assert.False(Shown(Find("ContinueButton"), view));
                Assert.False(Shown(Find("CancelImportButton"), view));

                WpfTestHost.Pump(page.ImportCommand.ExecuteAsync());
                Assert.Equal(ImportStep.Result, page.Step);
                page.IsRejectionsExpanded = true;
                BackupsPageTests.RenderEverywhere(content, "Importar-resultado");
                Layout(content);
                Assert.False(Shown(Find("BackButton"), view));
                Assert.True(Shown(Find("StartOverButton"), view));

                page.StartOverCommand.Execute(null);
                page.ContinueCommand.Execute(null);
                var broken = Path.Combine(NewDirectory(), "export.csv");
                File.WriteAllText(broken, "coluna1,coluna2\n", new UTF8Encoding(false));
                fixture.Picker.NextPath = broken;
                page.ChooseFileCommand.Execute(null);
                page.ContinueCommand.Execute(null);
                WpfTestHost.Pump(page.ImportCommand.ExecuteAsync());
                Assert.Equal(ImportStep.File, page.Step);
                BackupsPageTests.RenderEverywhere(content, "Importar-erro");
                BackupsPageTests.AssertNoticeTextWraps(view);

                // Cancelada a meio, com entradas já guardadas: aviso, não sucesso.
                page.StartOverCommand.Execute(null);
                page.ContinueCommand.Execute(null);
                fixture.Vault.AfterEachImportedEntry = count => { if (count == 237) page.CancelCommand.Execute(null); };
                fixture.Picker.NextPath = WriteCsv([.. Enumerable.Range(0, 400).Select(index => $"Conta {index},https://h{index}.example.invalid,user.{index},synthetic-{index},")]);
                page.ChooseFileCommand.Execute(null);
                page.ContinueCommand.Execute(null);
                WpfTestHost.Pump(page.ImportCommand.ExecuteAsync());
                fixture.Vault.AfterEachImportedEntry = null;
                Assert.Equal(ImportOutcome.Cancelled, page.Outcome);
                BackupsPageTests.RenderEverywhere(content, "Importar-cancelada");
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    /// <summary>A janela de teste nunca é mostrada, por isso IsVisible é sempre falso: conta a visibilidade de cada antepassado.</summary>
    private static bool Shown(FrameworkElement element, FrameworkElement root)
    {
        for (DependencyObject? node = element; node is not null && !ReferenceEquals(node, root); node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    private static void Layout(FrameworkElement content)
    {
        WindowLayout.Apply(content, 1180, 720);
        BackupsPageTests.Layout(content, new Size(1180, 720));
    }

    [Fact]
    public async Task TheConfirmStepPreviewsTheRowsWithoutPasswordsAndWithoutWriting()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        var before = fixture.Vault.Items.Count;
        fixture.Picker.NextPath = WriteCsv(
            "Conta A,https://a.example.invalid,user.a,synthetic-secret-a,",
            "Conta A2,https://a.example.invalid,user.a,synthetic-secret-b,",
            ",,,synthetic-secret-c,");
        page.ChooseFileCommand.Execute(null);
        page.ContinueCommand.Execute(null);
        page.ContinueCommand.Execute(null);
        await page.PreviewTask;

        Assert.Equal(ImportStep.Confirm, page.Step);
        Assert.True(page.HasPreviewResult);
        Assert.Equal((1, 1, 1), (page.PreviewNewCount, page.PreviewDuplicateCount, page.PreviewInvalidCount));
        Assert.Equal(3, page.PreviewRows.Count);
        var shown = string.Join("|", page.PreviewRows.Select(r => $"{r.StatusLabel} {r.Name} {r.Username} {r.Detail} {r.AccessibleName}")) + page.PreviewSummary;
        Assert.DoesNotContain("synthetic-secret", shown);
        Assert.Equal(before, fixture.Vault.Items.Count);

        page.IsDuplicateFilter = true;
        Assert.Single(page.PreviewRows);
        Assert.Equal("Conta A2", page.PreviewRows[0].Name);

        // Importar continua a funcionar depois da pré-visualização.
        await page.ImportCommand.ExecuteAsync();
        Assert.Equal(1, page.Imported);
    }

    [Fact]
    public async Task ThePreviewListShowsMoreRowsOnRequest()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var page = fixture.Shell.ImportPage;
        fixture.Picker.NextPath = WriteCsv(Enumerable.Range(0, 250).Select(i => $"Conta {i},https://h{i}.example.invalid,user,synthetic-{i},").ToArray());
        page.ChooseFileCommand.Execute(null);
        page.ContinueCommand.Execute(null);
        page.ContinueCommand.Execute(null);
        await page.PreviewTask;

        Assert.Equal(100, page.PreviewRows.Count);
        Assert.True(page.CanShowMorePreview);
        page.ShowMorePreviewCommand.Execute(null);
        page.ShowMorePreviewCommand.Execute(null);
        Assert.Equal(250, page.PreviewRows.Count);
        Assert.False(page.CanShowMorePreview);
    }

    private static async Task ImportAsync(PresentationFixture fixture, string path)
    {
        var page = fixture.Shell.ImportPage;
        fixture.Picker.NextPath = path;
        page.ChooseFileCommand.Execute(null);
        await ConfirmAndImportAsync(page);
    }

    /// <summary>O caminho do utilizador: Continuar até ao passo Confirmar e aí «Importar passwords».</summary>
    internal static async Task ConfirmAndImportAsync(ImportViewModel page)
    {
        Assert.False(page.IsResultStep, "a partir do resultado, começa-se outra vez");
        while (!page.IsConfirmStep)
        {
            Assert.True(page.ContinueCommand.CanExecute(null));
            page.ContinueCommand.Execute(null);
        }
        await page.ImportCommand.ExecuteAsync();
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
