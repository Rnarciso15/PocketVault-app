// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

/// <summary>
/// Janela de ativação. Toda a lógica vive em <see cref="ActivationViewModel"/>. Fechar sem ativar equivale a «Sair»:
/// sem ativação a aplicação não abre o cofre. O resultado fica em <see cref="IsActivated"/>.
/// </summary>
public partial class ActivationWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly ActivationViewModel _model;
    private bool _finished;

    public ActivationWindow(ActivationViewModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        model.Activated += OnActivated;
        model.ExitRequested += OnExitRequested;
        model.PropertyChanged += OnModelChanged;
        Loaded += async (_, _) =>
        {
            TitleText.Focus();
            await model.InitializeAsync();
        };
        Closing += OnClosing;
        Closed += (_, _) => { model.Activated -= OnActivated; model.ExitRequested -= OnExitRequested; model.PropertyChanged -= OnModelChanged; };
    }

    public bool IsActivated { get; private set; }

    private void OnActivated(object? sender, EventArgs e)
    {
        if (_finished) return;
        _finished = true;
        IsActivated = true;
        Close();
    }

    private void OnExitRequested(object? sender, EventArgs e)
    {
        if (_finished) return;
        _finished = true;
        Close();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Leitores de ecrã anunciam o título novo quando o estado muda.
        if (e.PropertyName == nameof(ActivationViewModel.Title)) TitleText.Focus();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _finished = true;
        // Fechar a janela a meio da espera não deixa o recetor local do browser aberto.
        if (!IsActivated) _model.CancelCommand.Execute(null);
    }
}
