// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace PocketVault.App.Localization;

/// <summary>
/// <c>{loc:F Chave, Caminho}</c>: texto localizado com um valor ligado (<c>{0}</c>), por exemplo
/// <c>{loc:F Backups_RestaurarOBackupDe, Title}</c>. Substitui <c>StringFormat</c> com texto, que não troca de idioma.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class FExtension : MarkupExtension
{
    public FExtension() { }
    public FExtension(string key, string path) { Key = key; Path = path; }

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    [ConstructorArgument("path")]
    public string Path { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var multi = new MultiBinding { Converter = FormatConverter.Instance, Mode = BindingMode.OneWay };
        multi.Bindings.Add(new System.Windows.Data.Binding("[" + Key + "]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
        multi.Bindings.Add(new System.Windows.Data.Binding(Path) { Mode = BindingMode.OneWay });
        return multi.ProvideValue(serviceProvider);
    }

    private sealed class FormatConverter : IMultiValueConverter
    {
        public static readonly FormatConverter Instance = new();

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            values.Length >= 2 && values[0] is string format ? string.Format(Loc.Culture, format, values.Skip(1).ToArray()) : "";

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
