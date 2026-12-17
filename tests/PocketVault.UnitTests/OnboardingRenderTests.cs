// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PocketVault.App.Presentation;
using PocketVault.App.Views;
using PocketVault.Application.Onboarding;
using PocketVault.Application.Privacy;

namespace PocketVault.UnitTests;

/// <summary>
/// O tutorial inicial desenhado de verdade em WPF: cada um dos seis passos cabe na janela, «Saltar» e o botão principal
/// estão visíveis com nome de automação, e (com POCKETVAULT_TEST_RENDER_DIR) deixa os PNG para inspeção.
/// </summary>
public sealed class OnboardingRenderTests
{
    private sealed class State : IOnboardingStateStore
    {
        public OnboardingOutcome Load() => OnboardingOutcome.Pending;
        public void Save(OnboardingOutcome outcome) { }
    }

    private sealed class Logos : ISiteLogosPreferenceStore
    {
        public bool Load() => false;
        public void Save(bool enabled) { }
    }

    private sealed class Host : IOnboardingHost
    {
        public int AutoLockMinutes => 5;
        public int ClipboardSeconds => 30;
        public IReadOnlyList<int> AllowedMinutes { get; } = [1, 5, 15, 30];
        public IReadOnlyList<int> AllowedClipboardSeconds { get; } = [10, 20, 30, 60, 120];
        public Task<bool> ApplyTimingsAsync(int minutes, int clipboardSeconds, CancellationToken cancellationToken) => Task.FromResult(true);
        public void Navigate(string page) { }
        public void OpenExtensionHelp() { }
    }

    [Fact]
    public void Every_step_renders_and_fits_with_skip_and_the_primary_button_visible()
    {
        WpfTestHost.Run(() =>
        {
            var model = new OnboardingViewModel(new State(), new Logos());
            model.Attach(new Host());
            model.Start();
            var window = new OnboardingWindow(model);
            try
            {
                var content = (FrameworkElement)window.Content;
                // O fundo é o da janela: sem ele o conteúdo desenha-se sobre branco e o texto claro some-se nas capturas.
                if (content is Panel panel) panel.Background = window.Background;
                var size = new Size(560, 520);
                content.Measure(new Size(size.Width, double.PositiveInfinity)); // 1.ª medição: ainda sem os modelos aplicados
                var heights = new List<double>();
                for (var step = 0; step < model.Steps.Count; step++)
                {
                    content.Measure(new Size(size.Width, double.PositiveInfinity));
                    Assert.True(content.DesiredSize.Height <= size.Height, $"Passo {step + 1} não cabe: {content.DesiredSize.Height}");
                    heights.Add(content.DesiredSize.Height);
                    DesignSystemTests.Render(content, $"Tutorial-passo{step + 1}-{model.Current.Id}", size);
                    var buttons = AllButtons(content);
                    var skip = buttons.Single(button => AutomationProperties.GetAutomationId(button) == "OnboardingSkip");
                    var primary = buttons.Single(button => AutomationProperties.GetAutomationId(button) == "OnboardingPrimary");
                    Assert.Equal("Saltar o tutorial", AutomationProperties.GetName(skip));
                    Assert.Equal(model.PrimaryLabel, primary.Content);
                    Assert.True(skip.IsVisible || skip.Visibility == Visibility.Visible);
                    model.NotNowCommand.Execute(null);
                }
                // Altura estável: os botões não saltam de um passo para o outro.
                Assert.True(heights.Max() - heights.Min() < 1, string.Join(", ", heights));
            }
            finally { window.Close(); }
        });
    }

    private static IReadOnlyList<Button> AllButtons(DependencyObject root)
    {
        var found = new List<Button>();
        void Walk(DependencyObject node)
        {
            if (node is Button button) found.Add(button);
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        return found;
    }
}
