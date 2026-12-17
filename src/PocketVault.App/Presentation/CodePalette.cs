// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Media;
using PocketVault.Core.Notes;

using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace PocketVault.App.Presentation;

/// <summary>
/// As cores do código e do texto de Markdown, tiradas dos tokens do design system.
/// </summary>
/// <remarks>
/// Havia duas coleções de literais (a pré-visualização em <c>FlowDocument</c> e os blocos de
/// código das notas), ambas da paleta violeta anterior, e a pré-visualização ainda pedia chaves
/// <c>VaultText</c> e <c>VaultCode*</c> que já não existem no dicionário — por isso caía sempre
/// no literal. O comentário a #7E889A tinha 4,02:1 sobre a superfície 1 do bloco de código (o
/// mínimo é 4,5:1). Agora cada tipo de token aponta para um token <c>Pv.*</c>, medido nos dois
/// testes de contraste, e o literal só existe como último recurso para quem corre sem
/// dicionário (um teste sem Application).
/// </remarks>
internal static class CodePalette
{
    /// <summary>O pincel do tema para a chave, ou o literal do token se o tema não estiver carregado.</summary>
    public static Brush Resolve(ResourceDictionary? palette, string key, byte r, byte g, byte b)
    {
        if ((palette ?? System.Windows.Application.Current?.Resources) is { } resources
            && resources[key] is Brush themed)
            return themed;

        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    // Os literais de recurso são os valores dos tokens PvDs.* no momento em que esta tabela foi
    // escrita (design-system/generated/PocketVaultTokens.xaml); o tema continua a ter a palavra.
    public static Brush Text(ResourceDictionary? palette = null) => Resolve(palette, "Pv.Text1", 0xF2, 0xF5, 0xFA);
    public static Brush Muted(ResourceDictionary? palette = null) => Resolve(palette, "Pv.Text2", 0xC4, 0xC6, 0xCC);
    public static Brush Accent(ResourceDictionary? palette = null) => Resolve(palette, "Pv.Accent", 0x9B, 0xCA, 0xFF);
    public static Brush CodeBackground(ResourceDictionary? palette = null) => Resolve(palette, "Pv.Surface1", 0x28, 0x2A, 0x2F);
    public static Brush CodeBorder(ResourceDictionary? palette = null) => Resolve(palette, "Pv.BorderSubtle", 0x38, 0x3C, 0x43);

    public static Brush Token(CodeTokenKind kind, ResourceDictionary? palette = null) => kind switch
    {
        CodeTokenKind.Keyword => Accent(palette),
        CodeTokenKind.String => Resolve(palette, "Pv.Success", 0x3D, 0xD6, 0x8C),
        CodeTokenKind.Comment => Resolve(palette, "Pv.Text3", 0x9E, 0xA2, 0xAB),
        CodeTokenKind.Number => Resolve(palette, "Pv.Warning", 0xE9, 0xC4, 0x6A),
        CodeTokenKind.Tag => Resolve(palette, "Pv.Info", 0x6B, 0xA8, 0xFF),
        _ => Text(palette)
    };
}
