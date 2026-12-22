// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Data;
using System.Windows.Markup;

namespace PocketVault.App.Localization;

/// <summary>
/// <c>{loc:T Chave}</c>: texto localizado que se atualiza quando o idioma muda (ligação ao indexador de <see cref="Loc"/>).
/// Serve em qualquer propriedade de dependência de texto: <c>Text</c>, <c>Content</c>, <c>ToolTip</c>, <c>Header</c>,
/// <c>AutomationProperties.Name</c>, <c>Title</c>…
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) { Key = key; }

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new System.Windows.Data.Binding("[" + Key + "]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
