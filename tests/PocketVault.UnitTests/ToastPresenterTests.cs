// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// Os avisos breves que substituíram a barra de estado. O que estes testes fixam: nenhuma
/// mensagem de problema desaparece sem ser vista, e as de navegação não viram ruído.
/// </summary>
public sealed class ToastPresenterTests
{
    [Theory]
    [InlineData("Não foi possível guardar. As tuas alterações foram mantidas.")]
    [InlineData("Dá um nome a esta palavra-passe.")]
    [InlineData("A palavra-passe principal atual está incorreta.")]
    [InlineData("Esta palavra-passe foi alterada noutro local. As tuas alterações foram mantidas.")]
    [InlineData("O nome é demasiado longo: 300 caracteres, o máximo é 200.")]
    [InlineData("Palavra-passe guardada, mas não foi possível atualizar a lista.")]
    public void ProblemsBecomeWarnings(string status)
    {
        var toast = ToastClassifier.Classify(status);
        Assert.NotNull(toast);
        Assert.Equal(ToastKind.Warning, toast.Kind);
        Assert.Equal(status, toast.Title);
    }

    [Theory]
    [InlineData("✓ Palavra-passe guardada", "Palavra-passe guardada")]
    [InlineData("✓ Palavra-passe principal alterada", "Palavra-passe principal alterada")]
    [InlineData("Website copiado.", "Website copiado.")]
    public void ConfirmationsBecomeSuccessWithoutTheTick(string status, string title)
    {
        var toast = ToastClassifier.Classify(status);
        Assert.NotNull(toast);
        Assert.Equal(ToastKind.Success, toast.Kind);
        Assert.Equal(title, toast.Title);
    }

    [Theory]
    [InlineData("Cofre desbloqueado")]
    [InlineData("As tuas palavras-passe.")]
    [InlineData("Palavra-passe aberta.")]
    [InlineData("")]
    [InlineData(null)]
    public void WhereThePersonAlreadyIsIsNotAnnouncedTwice(string? status) => Assert.Null(ToastClassifier.Classify(status));

    [Fact]
    public void EveryNavigationMessageIsQuiet()
    {
        foreach (var page in new[] { "Entradas", "Favoritos", "Categorias", "Gerador", "Backups", "Importar", "Segurança", "Atalhos", "Notas", "Documentos" })
        {
            using var fixture = new SyncFixture();
            fixture.Run(async f =>
            {
                await f.UnlockAsync();
                await f.Shell.NavigateAsync(page == "Entradas" ? "Favoritos" : "Entradas");
                f.Shell.Toasts.Clear();
                await f.Shell.NavigateAsync(page);
                Assert.Null(f.Shell.Toasts.Current);
            });
        }
    }

    [Fact]
    public async Task ANewToastReplacesTheOldOneAndExpires()
    {
        var presenter = new ToastPresenter();
        presenter.Show(new Toast(ToastKind.Success, "Primeiro", null, false), TimeSpan.FromSeconds(30));
        presenter.Show(new Toast(ToastKind.Warning, "Segundo", null, false), TimeSpan.FromMilliseconds(80));
        Assert.Equal("Segundo", presenter.Current?.Title);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (presenter.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.False(presenter.IsVisible);
    }

    [Fact]
    public async Task TheCopyToastCountsDownToTheClipboardClearing()
    {
        var presenter = new ToastPresenter();
        presenter.ShowCopied("Palavra-passe copiada", TimeSpan.FromMilliseconds(900));
        Assert.Equal("limpa em 1 s", presenter.Current?.Detail);
        Assert.True(presenter.Current?.ShowsProgress);

        await Task.Delay(500);
        Assert.InRange(presenter.Progress, 0, 0.9);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (presenter.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.False(presenter.IsVisible);
    }

    [Fact]
    public async Task LockingRemovesTheToastImmediately()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.Workspace.NewEntryAsync();
        await fixture.Shell.Workspace.SaveEntryAsync();
        Assert.Equal("Dá um nome a esta palavra-passe.", fixture.Shell.Toasts.Current?.Title);
        Assert.Equal(ToastKind.Warning, fixture.Shell.Toasts.Current?.Kind);

        await fixture.Shell.LockAsync();
        Assert.False(fixture.Shell.Toasts.IsVisible);
    }

    [Fact]
    public async Task NothingIsToastedWhileTheVaultIsLocked()
    {
        await using var fixture = new PresentationFixture();
        await fixture.Shell.Workspace.SaveEntryAsync();
        Assert.Equal("Desbloqueia o cofre primeiro.", fixture.Shell.Status);
        Assert.False(fixture.Shell.Toasts.IsVisible);
    }

    /// <summary>Corre um corpo assíncrono até ao fim, com a fixture descartada no fim.</summary>
    private sealed class SyncFixture : IDisposable
    {
        private readonly PresentationFixture _fixture = new();
        public void Run(Func<PresentationFixture, Task> body) => body(_fixture).GetAwaiter().GetResult();
        public void Dispose() => _fixture.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
