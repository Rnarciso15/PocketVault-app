// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using PocketVault.App;
using PocketVault.App.Presentation;
using Xunit.Abstractions;

namespace PocketVault.UnitTests;

/// <summary>
/// O tamanho mínimo da janela decidido pelo que o WPF desenha, e não copiado do protótipo.
/// </summary>
/// <remarks>
/// Para cada tamanho candidato mede-se o tamanho natural do que não pode ser cortado — a
/// navegação inteira com o rodapé, a coluna da autenticação, as ações da password no detalhe e o
/// cabeçalho do detalhe — e compara-se com o espaço que o layout lhe deu. O mínimo é o menor
/// tamanho sem cortes; o teste exige que MinWidth e MinHeight sejam exatamente esse (em passos de
/// 10 px), para que uma mudança de layout que o altere obrigue a rever o número.
/// </remarks>
public sealed class WindowMinimumSizeTests(ITestOutputHelper output)
{
    private const double Step = 10;

    [Fact]
    public void TheMinimumWindowSizeIsTheSmallestWhereNothingIsCut()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                EntriesRenderTests.Seed(fixture);
                fixture.Totp.Enrolled = true;
                var content = (FrameworkElement)window.Content;

                // Bloqueado, no segundo passo: é a coluna de autenticação mais alta.
                WpfTestHost.Pump(fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only"));
                Assert.True(fixture.Shell.IsAwaitingSecondFactor);
                var lockedHeights = Heights(h => LockedCuts(window, content, new Size(910, h)));

                fixture.Shell.SecondFactorCode = fixture.Totp.ExpectedCode;
                WpfTestHost.Pump(fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync());
                Assert.True(fixture.Shell.IsUnlocked);
                var longEntry = fixture.Shell.Favorites.Items.OrderByDescending(item => item.Name.Length).First();
                WpfTestHost.Pump(fixture.Shell.Favorites.SelectAsync(longEntry));

                var unlockedHeights = Heights(h => UnlockedCuts(window, content, new Size(910, h)));
                var widths = new List<(double Width, List<string> Cuts)>();
                for (var width = 900.0; width >= 700; width -= Step)
                    widths.Add((width, UnlockedCuts(window, content, new Size(width, 560))));

                // Documentos é a página mais larga: lista fixa mais o detalhe com quatro ações numa
                // linha. É ela que decide o mínimo, por isso mede-se aqui, com um documento aberto.
                fixture.Documents.Activated = true;
                fixture.Documents.Items =
                [
                    PresentationTests.Document("Contrato de arrendamento 2026.pdf", 2_517_000, PocketVault.Core.Documents.DocumentAvailability.Available, 2),
                    PresentationTests.Document("Passaporte.png", 3_355_000, PocketVault.Core.Documents.DocumentAvailability.Available)
                ];
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Documentos"));
                WpfTestHost.Pump(fixture.Shell.Documents.RefreshAsync());
                fixture.Shell.Documents.Selected = fixture.Shell.Documents.Items.FirstOrDefault();
                Assert.NotNull(fixture.Shell.Documents.Selected);
                for (var index = 0; index < widths.Count; index++)
                {
                    var size = new Size(widths[index].Width, 560);
                    Layout(content, size);
                    var documents = FindVisualChildren<PocketVault.App.Views.DocumentsView>(content).Single();
                    var search = (FrameworkElement)documents.FindName("SearchBox");
                    // A pesquisa não pode encolher até ficar só a lupa: 120 px chega para «Pesquisar».
                    if (search.ActualWidth < 120) widths[index].Cuts.Add($"pesquisa dos Documentos com {search.ActualWidth:0} px");
                    // As ações quebram para duas linhas quando é preciso; o que não pode é um botão
                    // ficar mais estreito do que o seu texto — o rótulo encolhe sem se queixar.
                    var actions = (FrameworkElement)documents.FindName("DetailActions");
                    foreach (var action in FindVisualChildren<System.Windows.Controls.Button>(actions))
                    {
                        // DesiredSize inclui as margens; ActualWidth não. Sem as tirar, todos os botões pareciam curtos.
                        var needed = Natural(action, new Size(double.PositiveInfinity, double.PositiveInfinity)).Width - action.Margin.Left - action.Margin.Right;
                        if (needed > action.ActualWidth + 0.5)
                            widths[index].Cuts.Add($"«{action.Content}» precisa de {needed:0} px e tem {action.ActualWidth:0}");
                    }
                }
                WpfTestHost.Pump(fixture.Shell.NavigateAsync("Entradas"));

                foreach (var (h, cuts) in lockedHeights) output.WriteLine($"bloqueado  altura {h}: {(cuts.Count == 0 ? "sem cortes" : string.Join("; ", cuts))}");
                foreach (var (h, cuts) in unlockedHeights) output.WriteLine($"cofre      altura {h}: {(cuts.Count == 0 ? "sem cortes" : string.Join("; ", cuts))}");
                foreach (var (w, cuts) in widths) output.WriteLine($"cofre      largura {w}: {(cuts.Count == 0 ? "sem cortes" : string.Join("; ", cuts))}");

                var minHeight = Smallest(lockedHeights.Zip(unlockedHeights, (a, b) => (a.Height, Cuts: a.Cuts.Concat(b.Cuts).ToList())));
                var minWidth = Smallest(widths);
                output.WriteLine($"mínimo medido: {minWidth} × {minHeight}; janela declara {window.MinWidth} × {window.MinHeight}");

                Assert.Equal(minHeight, window.MinHeight);
                Assert.Equal(minWidth, window.MinWidth);

                // As páginas que ainda não migraram também têm de aguentar o mínimo: ficam em PNG para rever.
                var minimum = new Size(window.MinWidth, window.MinHeight);
                foreach (var page in new[] { "Categorias", "Gerador", "Backups", "Importar", "Segurança", "Notas", "Documentos", "Entradas" })
                {
                    WpfTestHost.Pump(fixture.Shell.NavigateAsync(page));
                    WindowLayout.Apply(content, minimum.Width, minimum.Height);
                    DesignSystemTests.Render(content, $"Minimo-{page}", minimum);
                }
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    /// <summary>O menor tamanho a partir do qual todos os maiores também passam.</summary>
    private static double Smallest(IEnumerable<(double Size, List<string> Cuts)> descending)
    {
        double smallest = double.NaN;
        foreach (var (size, cuts) in descending)
        {
            if (cuts.Count > 0) break;
            smallest = size;
        }
        Assert.False(double.IsNaN(smallest), "Nem o maior tamanho candidato passa sem cortes.");
        return smallest;
    }

    private static List<(double Height, List<string> Cuts)> Heights(Func<double, List<string>> check)
    {
        var results = new List<(double, List<string>)>();
        for (var height = 520.0; height >= 400; height -= Step) results.Add((height, check(height)));
        return results;
    }

    private static List<string> LockedCuts(MainWindow window, FrameworkElement content, Size size)
    {
        Layout(content, size);
        var cuts = new List<string>();
        var column = (FrameworkElement)((FrameworkElement)window.FindName("LockedLayer")).FindName("AuthColumn");
        var natural = Natural(column, new Size(column.ActualWidth, double.PositiveInfinity));
        // A coluna tem margens próprias; o que conta é caber na camada sem precisar de scroll.
        var needed = natural.Height + column.Margin.Top + column.Margin.Bottom;
        if (needed > size.Height + 0.5) cuts.Add($"autenticação precisa de {needed:0} px");
        Restore(content, size);
        return cuts;
    }

    private static List<string> UnlockedCuts(MainWindow window, FrameworkElement content, Size size)
    {
        Layout(content, size);
        var cuts = new List<string>();

        var sidebar = (FrameworkElement)window.FindName("Sidebar");
        var sidebarNatural = Natural(sidebar, new Size(sidebar.ActualWidth, double.PositiveInfinity));
        if (sidebarNatural.Height > sidebar.ActualHeight + 0.5) cuts.Add($"navegação precisa de {sidebarNatural.Height:0} px e tem {sidebar.ActualHeight:0}");

        var page = (FrameworkElement)window.FindName("FavoritesPage");
        var actions = (FrameworkElement)page.FindName("PasswordActions");
        var actionsNatural = Natural(actions, new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (actionsNatural.Width > actions.ActualWidth + 0.5) cuts.Add($"ações da palavra-passe precisam de {actionsNatural.Width:0} px e têm {actions.ActualWidth:0}");

        var header = (Grid)page.FindName("DetailHeader");
        // O nome quebra linha; o que não pode acontecer é ficar sem espaço para uma palavra curta.
        if (header.ColumnDefinitions[1].ActualWidth < 96) cuts.Add($"nome no detalhe com {header.ColumnDefinitions[1].ActualWidth:0} px");

        Restore(content, size);
        return cuts;
    }

    private static void Layout(FrameworkElement content, Size size)
    {
        WindowLayout.Apply(content, size.Width, size.Height);
        content.Measure(size);
        content.Arrange(new Rect(size));
        content.UpdateLayout();
    }

    private static List<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        var found = new List<T>();
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is T match) found.Add(match);
            found.AddRange(FindVisualChildren<T>(child));
        }
        return found;
    }

    private static Size Natural(FrameworkElement element, Size constraint)
    {
        element.Measure(constraint);
        return element.DesiredSize;
    }

    private static void Restore(FrameworkElement content, Size size)
    {
        foreach (var element in new[] { content })
        {
            element.InvalidateMeasure();
            Layout(element, size);
        }
    }
}
