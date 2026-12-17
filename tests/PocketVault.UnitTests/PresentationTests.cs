// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media;

namespace PocketVault.UnitTests;

public sealed class PresentationTests
{
    [Fact]
    public void SidebarUsesTheApprovedPocketVaultBrandAsset()
    {
        WpfTestHost.Run(() =>
        {
            var window = new PocketVault.App.MainWindow();
            var logo = Assert.IsType<System.Windows.Controls.Image>(window.FindName("BrandLogo"));
            var bitmap = Assert.IsAssignableFrom<BitmapSource>(logo.Source);
            Assert.Equal(48, bitmap.PixelWidth);
            Assert.Equal(48, bitmap.PixelHeight);
            Assert.Equal(24d, logo.Width);
            Assert.Equal(24d, logo.Height);
        });
    }

    [Fact]
    public void ShellAndThemeLoadWithoutStartingApplicationServices()
    {
        WpfTestHost.Run(() =>
        {
                Assert.NotNull(System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/PocketVault.App;component/Assets/PocketVault.MultiSize.ico")));
                Assert.NotNull(System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/PocketVault.App;component/Assets/PocketVault-48.png")));
                Assert.NotNull(System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/PocketVault.App;component/Assets/PocketVault-96.png")));
                Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(Color.FromRgb(164, 119, 255), Wpf.Ui.Appearance.ApplicationTheme.Dark, false, false);
                var window = new PocketVault.App.MainWindow();
                var titleBar = Assert.IsType<Wpf.Ui.Controls.TitleBar>(window.FindName("WindowTitleBar"));
                Assert.True(titleBar.ShowMinimize);
                Assert.True(titleBar.ShowMaximize);
                Assert.True(titleBar.ShowClose);
                var fixture = new PresentationFixture();
                // Modal is exercised explicitly below; do not enqueue its native host during page renders.
                window.DataContext = fixture.Shell;
                var content = (FrameworkElement)window.Content;
                Render(content, "Locked");
                var lockedView = Assert.Single(FindVisualChildren<PocketVault.App.Views.LockedView>(content));
                var loginLogo = Assert.IsType<System.Windows.Controls.Image>(lockedView.FindName("LoginLogo"));
                Assert.NotNull(loginLogo.Source);
                Render(content, "Locked-Compact", new Size(900, 480));
                Assert.Equal(Visibility.Visible, loginLogo.Visibility);
                Assert.True(loginLogo.ActualHeight > 0);
                Render(content, "Locked");
                var passwordControls = FindVisualChildren<PocketVault.App.Views.RevealablePasswordBox>(lockedView);
                Assert.True(passwordControls.Count >= 2);
                var passwordControl = passwordControls[0];
                var masked = Assert.IsType<System.Windows.Controls.PasswordBox>(passwordControl.FindName("SecretBox"));
                var revealSurface = Assert.IsType<System.Windows.Controls.Border>(passwordControl.FindName("RevealSurface"));
                var revealed = Assert.IsType<System.Windows.Controls.TextBlock>(passwordControl.FindName("RevealedText"));
                var revealButton = Assert.IsType<System.Windows.Controls.Button>(passwordControl.FindName("RevealButton"));
                masked.Password = "synthetic-only";
                revealButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Assert.Equal(0, masked.Opacity);
                Assert.False(masked.IsHitTestVisible);
                Assert.Equal(Visibility.Visible, revealSurface.Visibility);
                Assert.Equal(masked.Password.Length, revealed.Text.Length);
                Render(content, "Locked-Revealed");
                Assert.Equal(masked.Password.Length, revealed.Text.Length);
                revealButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Assert.Equal(1, masked.Opacity);
                Assert.True(masked.IsHitTestVisible);
                Assert.Equal(Visibility.Collapsed, revealSurface.Visibility);
                Assert.Empty(revealed.Text);
                passwordControl.Clear();
                Pump(fixture.UnlockAsync());
                foreach (var (name, user, category, url) in new[]
                {
                    ("Favorito Alpha", "alpha.synthetic", "Pessoal", "https://alpha.example.invalid"),
                    ("Favorito Beta", "beta.synthetic", "Trabalho", "https://beta.example.invalid"),
                    ("Favorito Gamma", "gamma.synthetic", "Lazer", ""),
                    ("Favorito Delta", "delta.synthetic", "Trabalho", "https://delta.example.invalid"),
                    ("Favorito Epsilon", "epsilon.synthetic", "Pessoal", "")
                }) fixture.Vault.Items.Add(new(Guid.NewGuid(), name, user, "synthetic-only", url, "Dados sintéticos para render.", category, [], true, 1));
                Pump(fixture.Shell.Workspace.ReloadEntriesAsync());
                foreach (var page in new[] { "Entradas", "Favoritos", "Categorias", "Gerador", "Backups", "Importar", "Segurança" })
                {
                    Pump(fixture.Shell.NavigateAsync(page));
                    Assert.Equal(page, fixture.Shell.Section);
                    foreach (var size in new[] { new Size(900, 580), new Size(1180, 720), new Size(1536, 1024) })
                    {
                        content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
                        Assert.True(double.IsFinite(content.ActualWidth) && content.ActualWidth > 0);
                    }
                    Render(content, page == "Entradas" ? "Palavras-passe" : page, new Size(1180, 720));
                    if (page is "Entradas" or "Favoritos")
                    {
                        // A estrela da linha só existe à vista nas favoritas, e é cheia.
                        var stars = FindVisualChildren<PocketVault.App.Presentation.PvIcon>(content)
                            .Where(icon => icon.Name == "FavoriteStar" && icon.DataContext is PocketVault.App.Presentation.FavoriteCardItem).ToArray();
                        Assert.NotEmpty(stars);
                        foreach (var star in stars)
                        {
                            var favorite = ((PocketVault.App.Presentation.FavoriteCardItem)star.DataContext).IsFavorite;
                            Assert.Equal(favorite ? Visibility.Visible : Visibility.Collapsed, star.Visibility);
                            // Aviso/estrela: valor do token oficial PvDs.Color.Status.Warning (#e9c46a), unificado com o Help.
                            Assert.Equal(Color.FromRgb(0xE9, 0xC4, 0x6A), ((SolidColorBrush)star.Fill!).Color);
                        }
                    }
                    if (page == "Categorias")
                    {
                        Render(content, "Pastas-1606x979", new Size(1606, 979));
                    }
                    if (page == "Segurança")
                    {
                        // A password principal muda-se num diálogo: a página não tem campos de password.
                        var security = Assert.Single(FindVisualChildren<PocketVault.App.Views.SecurityView>(content));
                        Assert.NotNull(security.FindName("ChangePasswordButton"));
                        Assert.Empty(FindVisualChildren<PocketVault.App.Views.RevealablePasswordBox>(security));
                    }
                    if (page is "Entradas" or "Favoritos" or "Categorias" or "Gerador" or "Segurança")
                        Render(content, (page == "Entradas" ? "Palavras-passe" : page) + "-900x580", new Size(900, 580));
                }
                // A página dos documentos com cartões a sério. A grelha só se vê com itens, e
                // sem isto metade da página nunca era desenhada.
                Pump(fixture.Shell.NavigateAsync("Documentos"));
                Assert.Equal("Documentos", fixture.Shell.Section);
                Render(content, "Documentos-Vazia", new Size(1180, 720));

                fixture.Documents.Activated = true;
                fixture.Documents.Items =
                [
                    Document("yt-dlp.exe", 18_707_578, PocketVault.Core.Documents.DocumentAvailability.Available, 1),
                    Document("Manual_PocketVault.pdf", 2_254_857, PocketVault.Core.Documents.DocumentAvailability.Available),
                    Document("foto-viagem.jpg", 3_586_764, PocketVault.Core.Documents.DocumentAvailability.Available),
                    Document("orcamento.xlsx", 913_408, PocketVault.Core.Documents.DocumentAvailability.Available, 2),
                    Document("plano-projeto.docx", 1_342_177, PocketVault.Core.Documents.DocumentAvailability.Available),
                    Document("apresentacao.pptx", 4_299_161, PocketVault.Core.Documents.DocumentAvailability.Missing),
                    Document("arquivo.zip", 12_960_072, PocketVault.Core.Documents.DocumentAvailability.Available),
                    Document("notas-importantes.txt", 4_096, PocketVault.Core.Documents.DocumentAvailability.Available),
                    Document("codigo.py", 6_144, PocketVault.Core.Documents.DocumentAvailability.Truncated)
                ];
                Pump(fixture.Shell.Documents.RefreshAsync());
                fixture.Shell.Documents.Selected = fixture.Shell.Documents.Items[0];

                Render(content, "Documentos", new Size(1180, 720));
                // A grelha tem de dar três, dois e um conforme a largura, sem esmagar cartões.
                Render(content, "Documentos-Larga", new Size(1606, 900));
                Render(content, "Documentos-Estreita", new Size(900, 720));

                var documentsView = Assert.Single(FindVisualChildren<PocketVault.App.Views.DocumentsView>(content));
                // Só os cartões visíveis: com nove documentos cabem todos ou quase todos.
                Assert.InRange(FindVisualChildren<System.Windows.Controls.ListBoxItem>(documentsView).Count, 1, 9);

                // Virtualização: com seiscentos documentos o painel constrói só os que se veem. O
                // WrapPanel anterior construía um cartão por documento — 26 441 visuais com mil.
                fixture.Documents.Items = [.. Enumerable.Range(0, 600).Select(index =>
                    Document($"sintetico-{index:D3}.txt", 1024 + index, PocketVault.Core.Documents.DocumentAvailability.Available))];
                Pump(fixture.Shell.Documents.RefreshAsync());
                content.Measure(new Size(1180, 720));
                content.Arrange(new Rect(0, 0, 1180, 720));
                content.UpdateLayout();
                Assert.Equal(600, fixture.Shell.Documents.Items.Count);
                var realisedDocuments = FindVisualChildren<System.Windows.Controls.ListBoxItem>(documentsView).Count;
                Assert.True(realisedDocuments is > 0 and < 40,
                    $"Cartões de documentos construídos: {realisedDocuments} de 600. Esperava só os visíveis.");

                // A página das notas com uma nota aberta. Sem isto o editor nunca é desenhado:
                // a superfície só existe quando há nota, e era metade da página por cobrir.
                Pump(fixture.Shell.NavigateAsync("Notas"));
                Assert.Equal("Notas", fixture.Shell.Section);
                Render(content, "Notas-Vazia", new Size(1180, 720));

                Pump(fixture.Shell.Notes.NewCommand.ExecuteAsync(null));
                fixture.Shell.Notes.Title = "teste";
                fixture.Shell.Notes.Content = string.Join("\n",
                    "# ola Adeus",
                    "",
                    "quero dizer adeus, com **negrito** e um `comando`",
                    "",
                    "- [x] Aprender PowerShell",
                    "- [ ] Criar projecto pessoal",
                    "- [ ] Rever notas antigas",
                    "",
                    "```powershell",
                    "ping",
                    "",
                    "Write-Host \"ola Adeus\"",
                    "```",
                    "",
                    "> Grandes ideias começam com uma nota.",
                    "");
                Render(content, "Notas", new Size(1180, 720));
                Render(content, "Notas-900x580", new Size(900, 580));
                Render(content, "Notas-Alta", new Size(1180, 1100));

                var notesView = Assert.Single(FindVisualChildren<PocketVault.App.Views.NotesView>(content));
                // Um só painel com formatação ao vivo: uma linha de Markdown por parágrafo, as tarefas desenhadas como caixas.
                // Se isto voltar a ser uma caixa de texto por bloco, a superfície deixou de ser a do editor da Web.
                var editor = Assert.Single(FindVisualChildren<PocketVault.App.Views.LiveMarkdownBox>(notesView));
                Assert.True(editor.DisplayLineCount >= 15, $"Só {editor.DisplayLineCount} linhas desenhadas.");
                Assert.Equal("☑  Aprender PowerShell", editor.DisplayText(4));
                Assert.Equal("Grandes ideias começam com uma nota.", editor.DisplayText(14));
                Assert.Empty(FindVisualChildren<System.Windows.Controls.CheckBox>(notesView));

                // A página de importação só mostra o resultado depois de importar, e é esse o
                // estado com os três contadores. Sem isto metade da página nunca é renderizada.
                Pump(fixture.Shell.NavigateAsync("Importar"));
                var exportDirectory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultTests", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(exportDirectory);
                var exportPath = Path.Combine(exportDirectory, "export.csv");
                File.WriteAllText(exportPath, string.Join("\n",
                    "name,url,username,password,note",
                    "Conta A,https://a.example.invalid,user.a,synthetic-a,",
                    "Conta B,https://b.example.invalid,user.b,synthetic-b,",
                    "Conta A repetida,https://a.example.invalid,user.a,synthetic-c,") + "\n", new System.Text.UTF8Encoding(false));
                fixture.Picker.NextPath = exportPath;
                fixture.Shell.ImportPage.ChooseFileCommand.Execute(null);
                Pump(ImportPageTests.ConfirmAndImportAsync(fixture.Shell.ImportPage));
                Assert.Equal(2, fixture.Shell.ImportPage.Imported);
                Assert.Equal(1, fixture.Shell.ImportPage.SkippedDuplicates);
                Assert.Equal(3, fixture.Shell.ImportPage.TotalInFile);
                Render(content, "Importar-Resultado", new Size(1180, 720));
                TestDirectory.Delete(exportDirectory);

                // Virtualização: com trezentas entradas, o painel só constrói as visíveis.
                for (var index = 0; index < 300; index++)
                    fixture.Vault.Items.Add(new(Guid.NewGuid(), $"Sintetica {index:D3}", $"user{index}.synthetic",
                        "synthetic-only", "", "Dados sintéticos.", "Pessoal", [], false, 1));
                Pump(fixture.Shell.LockAsync());
                Pump(fixture.UnlockAsync());
                Pump(fixture.Shell.NavigateAsync("Acesso rápido"));
                content.Measure(new Size(1180, 720));
                content.Arrange(new Rect(0, 0, 1180, 720));
                content.UpdateLayout();
                var entriesPage = Assert.IsType<PocketVault.App.Views.FavoritesView>(window.FindName("FavoritesPage"));
                Assert.True(fixture.Shell.Favorites.Items.Count >= 300, "A projeção não trouxe as entradas sintéticas.");
                Assert.Single(FindVisualChildren<System.Windows.Controls.VirtualizingStackPanel>(entriesPage));
                var realised = FindVisualChildren<System.Windows.Controls.ListBoxItem>(entriesPage).Count;
                Assert.True(realised is > 0 and < 40,
                    $"Linhas construídas: {realised} de {fixture.Shell.Favorites.Items.Count}. Esperava só as visíveis.");
                Render(content, "AcessoRapido-Virtualizado", new Size(1180, 720));

                // Inscrição TOTP: o QR só existe neste estado, e um código que não desenha
                // parece igual a um que desenha errado até alguém tentar lê-lo.
                Pump(fixture.Shell.NavigateAsync("Segurança"));
                Pump(fixture.Shell.Security.StartEnrolmentCommand.ExecuteAsync());
                content.Measure(new Size(1180, 720));
                content.Arrange(new Rect(0, 0, 1180, 720));
                content.UpdateLayout();
                Assert.True(fixture.Shell.Security.IsEnrolling);
                // Alto de propósito: o cartão de inscrição fica abaixo da dobra a 720, e uma
                // evidência que corta justamente o QR não serve para nada.
                Render(content, "Seguranca-Inscricao", new Size(1180, 1500));

                // O editor deixou de ser janela: aparece como camada dentro do shell, e é aí
                // que tem de ser renderizado. Se abrisse fora, este render não o apanhava.
                Pump(fixture.Shell.NavigateAsync("Categorias"));
                Pump(fixture.Shell.Workspace.NewEntryAsync());
                content.Measure(new Size(1180, 720));
                content.Arrange(new Rect(0, 0, 1180, 720));
                content.UpdateLayout();
                Assert.True(fixture.Shell.Workspace.ShowEditor);
                var layer = Assert.Single(FindVisualChildren<PocketVault.App.Views.EntryEditorView>(content));
                // A janela nunca é mostrada num render, portanto IsVisible é sempre falso; o
                // que interessa é a ligação ter posto a camada em Visible.
                var editorLayer = Assert.IsType<System.Windows.Controls.Grid>(window.FindName("EditorLayer"));
                Assert.Equal(Visibility.Visible, editorLayer.Visibility);
                Assert.NotEmpty(FindVisualChildren<PocketVault.App.Views.RevealablePasswordBox>(layer));
                Render(content, "Editor-Modal", new Size(1180, 720));
                // E desaparece com o estado: uma camada que aparece mas não sai é pior do
                // que uma janela, porque nem o X do Windows a fecha.
                fixture.Shell.Workspace.CloseEditor();
                content.UpdateLayout();
                Assert.False(fixture.Shell.Workspace.ShowEditor);
                Assert.Equal(Visibility.Collapsed, editorLayer.Visibility);
                Pump(fixture.Shell.LockAsync());
                Assert.Empty(fixture.Shell.Workspace.Draft.Password);
                // Exercise the window-local shortcut route with synthetic data and clipboard.
                Pump(fixture.UnlockAsync());
                Pump(fixture.Shell.NavigateAsync("Acesso rápido"));
                var copies = fixture.Clipboard.Copies;
                var focusedCard = new System.Windows.Controls.Button { DataContext = fixture.Shell.Favorites.Items[0] };
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.C, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, focusedCard));
                Assert.Equal(copies + 1, fixture.Clipboard.Copies);
                Assert.Equal(TimeSpan.FromSeconds(30), fixture.Clipboard.LastLifetime);
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.C, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift));
                Assert.Equal(copies + 1, fixture.Clipboard.Copies);
                var favoritesPage = Assert.IsType<PocketVault.App.Views.FavoritesView>(window.FindName("FavoritesPage"));
                var searchBox = Assert.IsAssignableFrom<System.Windows.Controls.TextBox>(favoritesPage.FindName("SearchBox"));
                searchBox.Text = "synthetic search";
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.F, System.Windows.Input.ModifierKeys.Control));
                Assert.Equal(searchBox.Text.Length, searchBox.SelectionLength);
                searchBox.Text = "";
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.N, System.Windows.Input.ModifierKeys.Control));
                Assert.True(fixture.Shell.Workspace.ShowEditor);
                fixture.Shell.Workspace.Draft.Name = "Synthetic shortcut entry";
                fixture.Shell.Workspace.CaptureDraftPassword("synthetic-only-shortcut");
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None));
                Assert.True(fixture.Shell.Workspace.ShowEditor); // The fixture chooses Cancel on unsaved changes.
                var beforeSave = fixture.Vault.Items.Count;
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.None));
                Assert.Equal(beforeSave, fixture.Vault.Items.Count);
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Control));
                Assert.Equal(beforeSave + 1, fixture.Vault.Items.Count);
                Assert.False(fixture.Shell.Workspace.ShowEditor);
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.N, System.Windows.Input.ModifierKeys.Control));
                fixture.Shell.Workspace.CaptureDraftPassword("synthetic-lock-shortcut");
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.L, System.Windows.Input.ModifierKeys.Control));
                Assert.True(fixture.Shell.IsLocked);
                Assert.False(fixture.Shell.Workspace.ShowEditor);
                Assert.Empty(fixture.Shell.Workspace.Draft.Password);
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.N, System.Windows.Input.ModifierKeys.Control));
                Pump(window.ExecuteShortcutAsync(System.Windows.Input.Key.C, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, focusedCard));
                Assert.False(fixture.Shell.Workspace.ShowEditor);
                Assert.Equal(copies + 1, fixture.Clipboard.Copies);
                Pump(fixture.DisposeAsync().AsTask());
                window.Close();
        });
    }

    private static void Pump(Task task)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _ = task.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
        if (!task.IsCompleted) System.Windows.Threading.Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }
    private static List<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        var found = new List<T>();
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) found.Add(match);
            found.AddRange(FindVisualChildren<T>(child));
        }
        return found;
    }

    /// <summary>Um documento sintético para desenhar a página. Partilhado com o teste do tamanho mínimo.</summary>
    internal static PocketVault.Core.Documents.DocumentListItem Document(string name, long bytes,
        PocketVault.Core.Documents.DocumentAvailability availability, int links = 0) =>
        new(new PocketVault.Core.Documents.DocumentMetadata(Guid.NewGuid(), Guid.NewGuid(), name, null,
            "application/octet-stream", bytes, new byte[32], PocketVault.Core.Documents.DocumentPolicy.ChunkCountFor(bytes),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            [.. Enumerable.Range(0, links).Select(_ => Guid.NewGuid())], 1), availability);

    private static void Render(FrameworkElement content, string name, Size? requestedSize = null)
    {
        var size = requestedSize ?? new Size(1180, 720);
        // Na aplicação a janela aplica as classes de tamanho no SizeChanged; aqui não há janela
        // mostrada, portanto o render faz o mesmo, ou uma captura a 900×580 mostraria a versão larga.
        PocketVault.App.Presentation.WindowLayout.Apply(content, size.Width, size.Height);
        content.Measure(size);
        content.Arrange(new Rect(0, 0, size.Width, size.Height));
        content.UpdateLayout();
        var directory = Environment.GetEnvironmentVariable("POCKETVAULT_TEST_RENDER_DIR");
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            var bitmap = new RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(content);
            Assert.True(bitmap.PixelWidth > 0);
            var saveScale = double.TryParse(Environment.GetEnvironmentVariable("POCKETVAULT_TEST_RENDER_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var forced) && forced is 1.25 or 1.5 or 2.0 ? forced : 1.0;
            if (directory is null || scale != saveScale) continue;
            Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(directory, name + ".png"));
            encoder.Save(output);
        }
    }
}
