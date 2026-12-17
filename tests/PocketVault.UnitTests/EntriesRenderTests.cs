// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// Entradas e o detalhe, com dados sintéticos parecidos com os do protótipo, nos três tamanhos
/// aprovados. Verifica que tudo desenha e que a lista com detalhe tem as larguras do protótipo;
/// com POCKETVAULT_TEST_RENDER_DIR definido deixa os PNG para a comparação lado a lado.
/// </summary>
public sealed class EntriesRenderTests
{
    private const string LongName = "Autoridade Tributária e Aduaneira — Portal das Finanças";
    private const string LongUser = "pessoa.com.um.endereco.muito.comprido@empresa-exemplo-com-nome-longo.pt";

    private static readonly (string Name, Size Size)[] Sizes =
    [
        ("normal", new Size(1180, 720)),
        ("compacta", new Size(900, 560)),
        ("critica", new Size(910, 480))
    ];

    [Fact]
    public void EntriesAndDetailRenderAtEveryPrototypeSize()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            var window = new MainWindow { DataContext = fixture.Shell };
            try
            {
                Seed(fixture);
                WpfTestHost.Pump(fixture.UnlockAsync());
                var favorites = fixture.Shell.Favorites;
                var content = (FrameworkElement)window.Content;

                RenderAll(content, "Entradas");

                var github = favorites.Items.Single(item => item.Name == "GitHub");
                WpfTestHost.Pump(favorites.SelectAsync(github));
                RenderAll(content, "Detalhe");
                var list = (System.Windows.Controls.ColumnDefinition)((FrameworkElement)window.FindName("FavoritesPage")).FindName("ListColumn");
                WindowLayout.Apply(content, 1180, 720);
                DesignSystemTests.Render(content, "Detalhe-larguras", new Size(1180, 720));
                Assert.Equal(320, list.ActualWidth);
                WindowLayout.Apply(content, 900, 560);
                DesignSystemTests.Render(content, "Detalhe-larguras", new Size(900, 560));
                Assert.Equal(256, list.ActualWidth);

                var longEntry = favorites.Items.Single(item => item.Name == LongName);
                WpfTestHost.Pump(favorites.SelectAsync(longEntry));
                WpfTestHost.Pump(favorites.ToggleRevealCommand.ExecuteAsync());
                Assert.True(favorites.IsPasswordRevealed);
                RenderAll(content, "DetalheLongoRevelado");

                WpfTestHost.Pump(favorites.SelectAsync(github));
                WpfTestHost.Pump(favorites.CopyDetailPasswordCommand.ExecuteAsync());
                Assert.True(fixture.Shell.Toasts.IsVisible);
                RenderAll(content, "DetalheCopiado");
            }
            finally
            {
                window.Close();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    internal static void RenderAll(FrameworkElement content, string name)
    {
        foreach (var (label, size) in Sizes)
        {
            WindowLayout.Apply(content, size.Width, size.Height);
            DesignSystemTests.Render(content, $"{name}-{label}", size);
            if (label == "compacta") DesignSystemTests.Render(content, $"{name}-{label}", size, 1.25);
            if (label == "critica") DesignSystemTests.Render(content, $"{name}-{label}", size, 1.5);
        }
    }

    internal static void Seed(PresentationFixture fixture)
    {
        fixture.Vault.Items.Clear();
        (string Name, string User, bool Favorite, string Folder, string Url, string Notes)[] rows =
        [
            ("Abril Seguros", "pessoa@exemplo.pt", false, "Casa", "https://www.abril-seguros.example", ""),
            ("Amazon", "pessoa@exemplo.pt", false, "Compras", "https://www.amazon.example", ""),
            (LongName, LongUser, false, "Casa", "https://www.portaldasfinancas.example/pt/main.jsp?body=/external/autenticacao-segura", "Acesso com o número de contribuinte. Renovar a palavra-passe todos os anos em março."),
            ("Dropbox", "pessoa@exemplo.pt", false, "Trabalho", "https://www.dropbox.example", ""),
            ("EDP Comercial", "cliente 000 000 000", false, "Casa", "", ""),
            ("GitHub", "pessoa-dev", true, "Trabalho", "https://github.example", "Conta principal de desenvolvimento. A verificação em dois passos está ligada na aplicação do telemóvel."),
            ("Gmail", "pessoa@exemplo.pt", true, "Pessoal", "https://mail.example", ""),
            ("LinkedIn", "pessoa@exemplo.pt", false, "Trabalho", "https://www.linkedin.com", ""),
            ("Netflix", "casa@exemplo.pt", false, "Casa", "https://www.netflix.example", ""),
            ("Spotify", "pessoa@exemplo.pt", true, "Pessoal", "https://www.spotify.example", ""),
            ("Vodafone", "910 000 000", false, "Casa", "", ""),
            ("Zoom", "pessoa@exemplo.pt", false, "Trabalho", "https://zoom.example", "")
        ];
        foreach (var row in rows)
            fixture.Vault.Items.Add(new LoginEntry(Guid.NewGuid(), row.Name, row.User, "K7#mQ9!vT2@pL8*Z-sintetica", row.Url, row.Notes, row.Folder, [], row.Favorite, 1));
    }
}
