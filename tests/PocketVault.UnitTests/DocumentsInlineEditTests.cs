// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PocketVault.App.Presentation;
using PocketVault.App.Views;
using PocketVault.Core.Documents;

using Button = System.Windows.Controls.Button;

namespace PocketVault.UnitTests;

/// <summary>
/// Documentos: ações icon-first, edição no sítio (F2, duplo clique, Ctrl+S, Esc) e o texto de bloqueio
/// (todas as funcionalidades estão sempre disponíveis, sem licença). Dados sintéticos.
/// </summary>
public sealed class DocumentsInlineEditTests
{
    private static void WithView(Action<PresentationFixture, DocumentsViewModel, DocumentsView> test)
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            Window? window = null;
            try
            {
                fixture.Documents.Items = [DocumentsPresentationTests.Item("contrato.pdf", DocumentAvailability.Available)];
                WpfTestHost.Pump(fixture.UnlockAsync());
                var documents = fixture.Shell.Documents;
                WpfTestHost.Pump(documents.RefreshAsync());
                documents.Selected = documents.Items.First();
                var view = new DocumentsView { DataContext = documents };
                window = new Window { Content = view, Width = 1180, Height = 720, Left = -20000, Top = -20000,
                    ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
                window.Show();
                window.UpdateLayout();
                WpfTestHost.Settle();
                test(fixture, documents, view);
            }
            finally
            {
                window?.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static Button ButtonNamed(DocumentsView view, string name) =>
        Descendants(view).OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);

    [Fact]
    public void TheImportButtonSaysAdicionarDocumento()
    {
        WithView((_, _, view) =>
        {
            var import = (Button)view.FindName("ImportButton");
            Assert.Equal("Adicionar documento ao cofre", AutomationProperties.GetName(import));
            Assert.Equal("Adicionar documento", import.Content);
            import.SetValue(Ui.IsBusyProperty, true);
            import.UpdateLayout();
            Assert.Equal("A adicionar…", import.Content);
            import.ClearValue(Ui.IsBusyProperty);
        });
    }

    [Fact]
    public void SecondaryActionsAreIconOnlyWithTooltipAndKeepTheirAccessibleNames()
    {
        WithView((_, documents, view) =>
        {
            foreach (var (name, tip) in new[]
            {
                ("Substituir o conteúdo do documento", "Substituir o conteúdo…"),
                ("Abrir cópia temporária fora do PocketVault", "Abrir cópia temporária fora do PocketVault…"),
                ("Editar nome e descrição do documento", "Editar nome e descrição (F2)"),
            })
            {
                var button = ButtonNamed(view, name);
                Assert.Null(button.Content);
                Assert.Equal(tip, button.ToolTip);
            }
            Assert.Equal("Apagar", ButtonNamed(view, "Apagar documento").Content);
            Assert.Equal("Exportar…", ButtonNamed(view, "Exportar documento").Content);

            WpfTestHost.Pump(documents.EditMetadataCommand.ExecuteAsync());
            view.UpdateLayout();
            var save = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, documents.SaveMetadataCommand));
            Assert.Equal("Guardar detalhes", save.Content);
            Assert.Equal("Guardar (Ctrl+S)", save.ToolTip);
            var cancel = ButtonNamed(view, "Descartar as alterações");
            Assert.Null(cancel.Content);
            Assert.Equal("Descartar", cancel.ToolTip);
        });
    }

    [Fact]
    public void F2AndDoubleClickStartEditingOnlyWhenTheCommandCanExecute()
    {
        WithView((_, documents, view) =>
            {
                var f2 = view.InputBindings.OfType<KeyBinding>().Single(binding => binding.Key == Key.F2 && binding.Modifiers == ModifierKeys.None);
                Assert.Same(documents.EditMetadataCommand, f2.Command);
                var title = (TextBlock)view.FindName("DocumentTitle");
                var click = title.InputBindings.OfType<MouseBinding>().Single();
                Assert.Equal(MouseAction.LeftDoubleClick, click.MouseAction);
                Assert.Same(documents.EditMetadataCommand, click.Command);

                Assert.True(f2.Command.CanExecute(null));
                if (f2.Command.CanExecute(null)) f2.Command.Execute(null);
                WpfTestHost.Settle();
                Assert.True(documents.IsEditingMetadata);
                // Já a editar, F2 não volta a reiniciar o rascunho.
                Assert.False(documents.EditMetadataCommand.CanExecute(null));
            });
    }

    [Fact]
    public void CtrlSAndEscapeMapToSaveAndCancelWhileEditing()
    {
        WithView((_, documents, view) =>
        {
            var save = view.InputBindings.OfType<KeyBinding>().Single(binding => binding.Key == Key.S && binding.Modifiers == ModifierKeys.Control);
            var cancel = view.InputBindings.OfType<KeyBinding>().Single(binding => binding.Key == Key.Escape && binding.Modifiers == ModifierKeys.None);
            Assert.Same(documents.SaveMetadataCommand, save.Command);
            Assert.Same(documents.CancelMetadataCommand, cancel.Command);
            Assert.False(save.Command.CanExecute(null));
            Assert.False(cancel.Command.CanExecute(null));

            WpfTestHost.Pump(documents.EditMetadataCommand.ExecuteAsync());
            Assert.True(documents.IsEditingMetadata);
            Assert.True(save.Command.CanExecute(null));
            cancel.Command.Execute(null);
            WpfTestHost.Settle();
            Assert.False(documents.IsEditingMetadata);
        });
    }

    /// <summary>
    /// A janela marca todo o Esc como tratado no PreviewKeyDown, por isso o KeyBinding da página nunca
    /// corre na aplicação real: o cancelamento tem de passar pelo despacho de atalhos da janela.
    /// </summary>
    [Fact]
    public void EscapeThroughTheWindowShortcutCancelsDocumentEditingOnlyOnTheActiveDocumentsPage()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            fixture.Documents.Items = [DocumentsPresentationTests.Item("contrato.pdf", DocumentAvailability.Available)];
            var window = new PocketVault.App.MainWindow { DataContext = fixture.Shell };
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Documentos"));
                var documents = fixture.Shell.Documents;
                WpfTestHost.Pump(documents.RefreshAsync());
                documents.Selected = documents.Items.First();

                // Página ativa, sem edição: nada a cancelar.
                WpfTestHost.Pump(window.ExecuteShortcutAsync(Key.Escape, ModifierKeys.None));
                Assert.False(documents.IsEditingMetadata);

                // Página ativa e a editar: Esc cancela.
                WpfTestHost.Pump(documents.EditMetadataCommand.ExecuteAsync());
                Assert.True(documents.IsEditingMetadata);
                WpfTestHost.Pump(window.ExecuteShortcutAsync(Key.Escape, ModifierKeys.None));
                Assert.False(documents.IsEditingMetadata);

                // Outra página ativa com a edição por terminar: o Esc não lhe toca.
                WpfTestHost.Pump(documents.EditMetadataCommand.ExecuteAsync());
                Assert.True(documents.IsEditingMetadata);
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Notas"));
                Assert.True(documents.IsEditingMetadata);
                WpfTestHost.Pump(window.ExecuteShortcutAsync(Key.Escape, ModifierKeys.None));
                Assert.True(documents.IsEditingMetadata);
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }
}
