// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Windows.Data;

namespace PocketVault.App.Presentation;

/// <summary>
/// Verdadeiro quando os dois identificadores são o mesmo: a linha da lista é a entrada aberta.
/// </summary>
/// <remarks>
/// A seleção fica no view model e não nos registos da lista, que são imutáveis e partilhados com a
/// reconstrução por identidade. Uma linha reciclada pela virtualização volta a perguntar.
/// </remarks>
public sealed class IdMatchConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is Guid row && values[1] is Guid selected && row == selected;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
