// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using PocketVault.App.Presentation;
using PocketVault.Application.Onboarding;

namespace PocketVault.App.Views;

/// <summary>
/// Janela do assistente inicial. Toda a lógica vive em <see cref="OnboardingViewModel"/>; aqui só se liga o
/// fecho ao resultado e se leva o foco para o título quando o passo muda (leitores de ecrã anunciam-no).
/// Fechar pelo X conta como «Saltar», para o assistente não reaparecer a cada desbloqueio.
/// </summary>
public partial class OnboardingWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly OnboardingViewModel _model;
    private bool _answered;

    public OnboardingWindow(OnboardingViewModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        model.Closed += OnModelClosed;
        model.PropertyChanged += OnModelChanged;
        PocketVault.App.DialogPlacement.KeepOnScreen(this);
        Loaded += (_, _) => StepTitle.Focus();
        Closing += OnClosing;
        Closed += (_, _) => { model.Closed -= OnModelClosed; model.PropertyChanged -= OnModelChanged; };
    }

    private void OnModelClosed(object? sender, OnboardingOutcome outcome)
    {
        var alreadyClosing = _answered;
        _answered = true;
        if (!alreadyClosing) Close();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.Current)) StepTitle.Focus();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_answered) return;
        _answered = true;
        _model.SkipCommand.Execute(null);
    }
}
