// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Windows.Data;
using Visibility = System.Windows.Visibility;

namespace PocketVault.App.Presentation;

/// <summary>
/// Mostra quando a propriedade é falsa. Usado onde dois painéis se substituem um ao outro e
/// só um pode estar visível: exprimir isso com duas propriedades convidava-as a divergir.
/// </summary>
public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Verdadeiro quando a propriedade é falsa: um campo ativo enquanto nada está a decorrer.</summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}
