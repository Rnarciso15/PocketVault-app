// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

/// <summary>
/// Preferências locais do editor de notas. Não são sensíveis (nada da nota, nenhum segredo): zoom do
/// texto e aspas/travessões tipográficos. Ficam fora do cofre, no perfil local.
/// </summary>
public sealed record NoteEditorPreferences(double Zoom = 1.0, bool SmartTypography = false)
{
    public const double MinimumZoom = 0.8;
    public const double MaximumZoom = 2.0;
    public const double ZoomStep = 0.1;

    /// <summary>Valores fora dos limites (ficheiro mexido à mão) voltam ao intervalo aceite.</summary>
    public NoteEditorPreferences Normalized() => this with
    {
        Zoom = double.IsFinite(Zoom) ? Math.Round(Math.Clamp(Zoom, MinimumZoom, MaximumZoom), 2) : 1.0
    };
}
