// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using PocketVault.App.Presentation;
using GeometryGroup = System.Windows.Media.GeometryGroup;

namespace PocketVault.UnitTests;

public sealed class QrCodeGeometryConverterTests
{
    private static object? Convert(object? value) =>
        new QrCodeGeometryConverter().Convert(value, typeof(object), null, CultureInfo.InvariantCulture);

    [Fact]
    public void AnEnrolmentUriBecomesASquareMatrixOfModules()
    {
        var geometry = Assert.IsType<GeometryGroup>(Convert("otpauth://totp/PocketVault?secret=JBSWY3DPEHPK3PXP&issuer=PocketVault"));

        Assert.NotEmpty(geometry.Children);
        // Um QR é quadrado, e a caixa que o envolve tem de o provar: uma matriz mal montada
        // desenha na mesma e só falha quando alguém tenta lê-la com o telemóvel.
        var bounds = geometry.Bounds;
        Assert.Equal(bounds.Width, bounds.Height);
        Assert.True(bounds.Width >= 21, "Nenhuma versão de QR é menor do que 21 módulos.");
        Assert.True(geometry.IsFrozen);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NothingToEncodeDrawsNothing(string? value) => Assert.Null(Convert(value));

    [Fact]
    public void ADifferentSecretDrawsADifferentCode()
    {
        var first = Assert.IsType<GeometryGroup>(Convert("otpauth://totp/PocketVault?secret=JBSWY3DPEHPK3PXP"));
        var second = Assert.IsType<GeometryGroup>(Convert("otpauth://totp/PocketVault?secret=KRSXG5CTMVRXEZLU"));

        Assert.NotEqual(first.Children.Count, second.Children.Count);
    }
}
