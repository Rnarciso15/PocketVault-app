// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;

using Size = System.Windows.Size;

namespace PocketVault.App.Presentation;

/// <summary>
/// Uma lista e o que vem logo a seguir a ela: a dica dos favoritos, a nota das pastas.
/// </summary>
/// <remarks>
/// O primeiro filho é a lista, virtualizada; os seguintes ficam por baixo dela. Uma lista curta
/// deixa a nota encostada ao último item, como no protótipo; uma lista comprida ocupa o que sobra
/// e desloca-se sozinha, com a nota sempre à vista. Numa grelha, uma linha Auto media a lista com
/// altura infinita e ela deixava de virtualizar; uma linha * levava a nota para o fundo da página.
/// </remarks>
public sealed class FooterPanel : System.Windows.Controls.Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count == 0) return new Size(0, 0);
        double footers = 0, width = 0;
        for (var index = 1; index < InternalChildren.Count; index++)
        {
            var footer = InternalChildren[index];
            footer.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            footers += footer.DesiredSize.Height;
            width = Math.Max(width, footer.DesiredSize.Width);
        }
        var list = InternalChildren[0];
        list.Measure(new Size(availableSize.Width, Math.Max(0, availableSize.Height - footers)));
        return new Size(Math.Max(width, list.DesiredSize.Width), list.DesiredSize.Height + footers);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 0) return finalSize;
        double footers = 0;
        for (var index = 1; index < InternalChildren.Count; index++) footers += InternalChildren[index].DesiredSize.Height;
        var list = InternalChildren[0];
        var top = Math.Max(0, Math.Min(list.DesiredSize.Height, finalSize.Height - footers));
        list.Arrange(new Rect(0, 0, finalSize.Width, top));
        for (var index = 1; index < InternalChildren.Count; index++)
        {
            var footer = InternalChildren[index];
            footer.Arrange(new Rect(0, top, finalSize.Width, footer.DesiredSize.Height));
            top += footer.DesiredSize.Height;
        }
        return finalSize;
    }
}
