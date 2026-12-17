// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using PocketVault.App;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// Os estados do ecrã bloqueado e do segundo passo, desenhados nos três tamanhos do protótipo.
/// Cada render verifica que a camada bloqueada cabe e desenha; com POCKETVAULT_TEST_RENDER_DIR
/// definido deixa os PNG para comparar com as folhas «Unlock · estados» e «MFA · estados».
/// </summary>
public sealed class LockedScreenRenderTests
{
    private static readonly (string Name, Size Size)[] Sizes =
    [
        ("normal", new Size(1180, 720)),
        ("compacta", new Size(900, 560)),
        ("critica", new Size(910, 480))
    ];

    [Fact]
    public void EveryLockedStateRendersAtEveryPrototypeSize()
    {
        WpfTestHost.Run(() =>
        {
            // Criar cofre, com a confirmação diferente.
            RenderState("CriarConfirmacaoDiferente", fixture =>
                WpfTestHost.Pump(fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-other")),
                shell => Assert.True(shell.HasConfirmationError));

            // Desbloquear: o cofre já existe (a fixture cria-o no primeiro desbloqueio).
            RenderState("Desbloquear", fixture => Relock(fixture), shell => Assert.False(shell.IsCreatingVault));

            RenderState("DesbloquearErro", fixture =>
            {
                Relock(fixture);
                fixture.Vault.RejectOpen = true;
                WpfTestHost.Pump(fixture.Shell.UnlockOrCreateAsync("synthetic-only", ""));
            }, shell => Assert.True(shell.HasUnlockError));

            RenderState("Mfa", fixture =>
            {
                fixture.Totp.Enrolled = true;
                WpfTestHost.Pump(fixture.UnlockAsync());
            }, shell => Assert.True(shell.IsAwaitingSecondFactor));

            RenderState("MfaErro", fixture =>
            {
                fixture.Totp.Enrolled = true;
                WpfTestHost.Pump(fixture.UnlockAsync());
                fixture.Shell.SecondFactorCode = "000000";
                WpfTestHost.Pump(fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync());
            }, shell => Assert.True(shell.HasSecondFactorError));
        });
    }

    private static void Relock(PresentationFixture fixture)
    {
        WpfTestHost.Pump(fixture.UnlockAsync());
        WpfTestHost.Pump(fixture.Shell.LockAsync());
    }

    private static void RenderState(string name, Action<PresentationFixture> arrange, Action<ShellViewModel> check)
    {
        var fixture = new PresentationFixture();
        var window = new MainWindow { DataContext = fixture.Shell };
        try
        {
            arrange(fixture);
            check(fixture.Shell);
            Assert.True(fixture.Shell.IsLocked);
            var content = (FrameworkElement)window.Content;
            foreach (var (label, size) in Sizes)
            {
                WindowLayout.Apply(content, size.Width, size.Height);
                DesignSystemTests.Render(content, $"Bloqueado-{name}-{label}", size);
                if (label == "compacta") DesignSystemTests.Render(content, $"Bloqueado-{name}-{label}", size, 1.25);
                if (label == "critica") DesignSystemTests.Render(content, $"Bloqueado-{name}-{label}", size, 1.5);
                var locked = (FrameworkElement)window.FindName("LockedLayer");
                // Um píxel de folga: com arredondamento de layout, 910 chega como 910,4.
                Assert.InRange(locked.ActualWidth, size.Width - 1, size.Width + 1);
                Assert.InRange(locked.ActualHeight, size.Height - 1, size.Height + 1);
            }
        }
        finally
        {
            window.Close();
            WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
        }
    }
}
