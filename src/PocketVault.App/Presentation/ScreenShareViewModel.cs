// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Application.Privacy;

namespace PocketVault.App.Presentation;

/// <summary>A opção «Esconder em partilhas de ecrã»: guarda a escolha e aplica-a às janelas já abertas e às futuras.</summary>
public sealed class ScreenShareViewModel : ObservableViewModel
{
    private readonly IScreenShareProtectionStore? _store;
    private bool _isHidden;

    public ScreenShareViewModel(IScreenShareProtectionStore? store = null)
    {
        _store = store;
        _isHidden = store?.Load() ?? false;
    }

    public bool IsHidden
    {
        get => _isHidden;
        set
        {
            if (_isHidden == value) return;
            try { _store?.Save(value); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return; }
            _isHidden = value;
            ScreenCaptureProtection.SetEnabled(value);
            Changed();
        }
    }

    /// <summary>Aplica a escolha guardada ao arranque.</summary>
    public void ApplyStored() => ScreenCaptureProtection.SetEnabled(_isHidden);
}
