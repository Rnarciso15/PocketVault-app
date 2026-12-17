// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.App.Views;
using PocketVault.Core.Documents;

using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using Size = System.Windows.Size;

namespace PocketVault.UnitTests;

/// <summary>
/// Documentos depois do redesenho: uma lista com o selo da extensão e um documento à direita, com
/// as ações todas num sítio só. Documentos sintéticos, nunca ficheiros reais.
/// </summary>
public sealed class DocumentsPageTests
{
    [Fact]
    public async Task TheListCountsSearchesAndSaysWhatIsMissing()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        Seed(fixture);
        await fixture.Shell.NavigateAsync("Documentos");
        var documents = fixture.Shell.Documents;

        Assert.Equal(3, documents.TotalCount);
        Assert.Equal(3, documents.Items.Count);
        Assert.False(documents.HasNoResults);

        documents.Search = "contrato";
        Assert.Single(documents.Items);
        Assert.Equal(3, documents.TotalCount);
        Assert.False(documents.HasNoResults);

        documents.Search = "inexistente";
        Assert.Empty(documents.Items);
        Assert.True(documents.HasNoResults);
        Assert.True(documents.IsEmptyState);

        documents.Search = "";
        Assert.Contains(documents.Items, item => !item.IsUsable);
    }

    [Fact]
    public async Task LateDocumentListCannotRepopulateThePageAfterLockClearsIt()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        Seed(fixture);
        var result = fixture.Documents.Items;
        fixture.Documents.PendingList = new TaskCompletionSource<IReadOnlyList<DocumentListItem>>(TaskCreationOptions.RunContinuationsAsynchronously);

        var refresh = fixture.Shell.Documents.RefreshAsync();
        fixture.Shell.Documents.Clear();
        fixture.Documents.PendingList.SetResult(result);
        await refresh;

        Assert.Empty(fixture.Shell.Documents.Items);
        Assert.Equal(0, fixture.Shell.Documents.TotalCount);
    }

    [Fact]
    public void ThePageRendersAtEveryPrototypeSizeWithTheActionsInOnePlace()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                Seed(fixture);
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Documentos"));
                WpfTestHost.Pump(fixture.Shell.Documents.RefreshAsync());
                fixture.Shell.Documents.Selected = fixture.Shell.Documents.Items.First(item => item.IsUsable);
                var content = (FrameworkElement)window.Content;

                EntriesRenderTests.RenderAll(content, "Documentos");

                // Um documento em falta diz-se na linha e no detalhe, e não num cartão à parte.
                fixture.Shell.Documents.Selected = fixture.Shell.Documents.Items.First(item => !item.IsUsable);
                EntriesRenderTests.RenderAll(content, "DocumentosEmFalta");

                WindowLayout.Apply(content, 1180, 720);
                DesignSystemTests.Render(content, "Documentos-larguras", new Size(1180, 720));
                var page = Descendants(content).OfType<DocumentsView>().Single();
                var list = (ListBox)page.FindName("DocumentList");
                Assert.Equal(380, ((FrameworkElement)page.FindName("ListPane")).ActualWidth + 40);

                // As quatro ações existem uma vez só, e nenhuma delas está escondida num menu.
                var actions = (FrameworkElement)page.FindName("DetailActions");
                // Só Apagar e Exportar… têm rótulo; Abrir fora e Substituir são só ícone, com o nome
                // acessível intacto e o ToolTip a dizer o que fazem.
                var names = Descendants(actions).OfType<Button>().Select(button => System.Windows.Automation.AutomationProperties.GetName(button)).ToArray();
                Assert.Equal(new[] { "Apagar documento", "Exportar documento", "Abrir cópia temporária fora do PocketVault", "Substituir o conteúdo do documento" }, names);
                Assert.Equal(3, list.Items.Count);

                // «A guardar…» e «A exportar…» vêm do estado ocupado do comando. Sem esta ligação o
                // texto nunca mudava, que é o que a página antiga mostrava durante a operação.
                var import = (Button)page.FindName("ImportButton");
                var export = Descendants(actions).OfType<Button>().Single(button => (string)button.Content == "Exportar…");
                foreach (var busy in new[] { import, export })
                    Assert.NotNull(System.Windows.Data.BindingOperations.GetBindingExpression(busy, Ui.IsBusyProperty));
                import.SetValue(Ui.IsBusyProperty, true);
                import.UpdateLayout();
                Assert.Equal("A adicionar…", import.Content);
                import.ClearValue(Ui.IsBusyProperty);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    /// <summary>
    /// No cofre verdadeiro o progresso de guardar, substituir e exportar chega da thread de trabalho da
    /// sessão. Com a janela real, a mensagem de progresso levantava um aviso breve fora da thread da
    /// interface, a exceção abortava a operação e o botão engolia-a: o documento não ficava guardado e
    /// ninguém era avisado.
    /// </summary>
    [Fact]
    public void ProgressFromTheWorkerThreadDoesNotAbortSavingReplacingOrExporting()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                fixture.Documents.ProgressFromWorkerThread = true;
                fixture.Documents.Items = [DocumentsPresentationTests.Item("relatorio.pdf", DocumentAvailability.Available)];
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Documentos"));
                var content = (FrameworkElement)window.Content;
                EntriesRenderTests.RenderAll(content, "Documentos-progresso");
                var documents = fixture.Shell.Documents;

                fixture.DocumentPicker.ImportPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "novo.txt");
                WpfTestHost.Pump(documents.ImportCommand.ExecuteAsync());
                WpfTestHost.Pump(Task.Delay(50));
                Assert.Equal(1, fixture.Documents.Imports);
                Assert.Equal("✓ «novo.txt» guardado no cofre", fixture.Shell.Status);

                fixture.Dialogs.Confirm = true;
                documents.Selected = documents.Items.First();
                WpfTestHost.Pump(documents.ReplaceCommand.ExecuteAsync());
                WpfTestHost.Pump(Task.Delay(50));
                Assert.Equal(1, fixture.Documents.Replacements);
                Assert.StartsWith("✓", fixture.Shell.Status);

                fixture.DocumentPicker.ExportPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pv-sintetico-" + Guid.NewGuid().ToString("N") + ".pdf");
                fixture.Dialogs.Confirm = true;
                documents.Selected = documents.Items.First();
                WpfTestHost.Pump(documents.ExportCommand.ExecuteAsync());
                WpfTestHost.Pump(Task.Delay(50));
                Assert.Equal(1, fixture.Documents.Exports);
                Assert.StartsWith("✓", fixture.Shell.Status);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    /// <summary>O aviso do texto em claro que sai do cofre, com as três saídas e nenhuma predefinida perigosa.</summary>
    [Fact]
    public void TheOpenOutsideDialogKeepsItsThreeAnswers()
    {
        WpfTestHost.Run(() =>
        {
            var dialog = new OpenOutsideDialog("Contrato de arrendamento 2026.pdf");
            try
            {
                var heading = (TextBlock)dialog.FindName("Heading");
                Assert.Contains("Contrato de arrendamento 2026.pdf", heading.Text);
                Assert.Equal(OpenOutsideDecision.Cancel, dialog.Decision);
                var cancel = (Button)dialog.FindName("CancelButton");
                Assert.True(cancel.IsDefault);
                Assert.True(cancel.IsCancel);

                DesignSystemTests.Render((FrameworkElement)dialog.FindName("Body"), "DocumentosAbrirFora", new Size(540, 300));
                DesignSystemTests.Render((FrameworkElement)dialog.FindName("Body"), "DocumentosAbrirFora", new Size(540, 300), 1.5);
            }
            finally { dialog.Close(); }
        });
    }

    private static void Seed(PresentationFixture fixture)
    {
        fixture.Documents.Activated = true;
        fixture.Documents.Items =
        [
            PresentationTests.Document("Contrato de arrendamento 2026.pdf", 2_517_000, DocumentAvailability.Available, 2),
            PresentationTests.Document("Passaporte.png", 3_355_000, DocumentAvailability.Available),
            PresentationTests.Document("Escritura da casa.pdf", 6_082_000, DocumentAvailability.Missing)
        ];
        WpfTestHost.Pump(fixture.Shell.Documents.RefreshAsync());
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
