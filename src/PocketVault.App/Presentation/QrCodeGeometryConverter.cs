// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Windows.Data;
using QRCoder;
using Geometry = System.Windows.Media.Geometry;
using GeometryGroup = System.Windows.Media.GeometryGroup;
using Rect = System.Windows.Rect;
using RectangleGeometry = System.Windows.Media.RectangleGeometry;

namespace PocketVault.App.Presentation;

/// <summary>
/// Desenha um URI como código QR, em geometria vetorial.
/// </summary>
/// <remarks>
/// Vetorial e não imagem: fica nítido em qualquer DPI e não passa por ficheiro nenhum. O URI
/// de inscrição contém o segredo TOTP, por isso este caminho não escreve nada em disco e não
/// guarda estado — a geometria vive enquanto o ecrã estiver aberto e desaparece com ele.
///
/// A correção de erros fica no nível M: o suficiente para um telemóvel ler um ecrã, sem
/// engordar a matriz ao ponto de os módulos ficarem pequenos de mais.
/// </remarks>
public sealed class QrCodeGeometryConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string text || string.IsNullOrWhiteSpace(text)) return null;
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var geometry = new GeometryGroup();
        for (var row = 0; row < data.ModuleMatrix.Count; row++)
        {
            var modules = data.ModuleMatrix[row];
            for (var column = 0; column < modules.Length; column++)
                if (modules[column]) geometry.Children.Add(new RectangleGeometry(new Rect(column, row, 1, 1)));
        }
        geometry.Freeze();
        return geometry;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
