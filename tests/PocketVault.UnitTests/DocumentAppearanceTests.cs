// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// O que um cartão diz sobre um ficheiro, e o que ele nunca diz.
/// </summary>
/// <remarks>
/// Regra de segurança: o selo segue a <b>última</b> extensão, como a política de execução (um `.pdf.exe` nunca mostra «Documento PDF»).
/// </remarks>
public sealed class DocumentAppearanceTests
{
    [Theory]
    [InlineData("relatorio.pdf", "Documento PDF", "PDF")]
    [InlineData("orcamento.xlsx", "Folha de cálculo Excel", "X")]
    [InlineData("plano.docx", "Documento Word", "W")]
    [InlineData("foto.JPG", "Imagem JPG", "JPG")]
    [InlineData("yt-dlp.exe", "Aplicação (exe)", "EXE")]
    [InlineData("notas.txt", "Documento de texto", "TXT")]
    public void KnownTypesGetTheirNameAndBadge(string fileName, string type, string badge)
    {
        var appearance = DocumentAppearances.For(fileName);

        Assert.Equal(type, appearance.TypeName);
        Assert.Equal(badge, appearance.Badge);
    }

    /// <summary>A extensão que conta é a última, como no <c>ShellExecutePolicy</c>.</summary>
    [Fact]
    public void ADoubleExtensionIsJudgedByItsLast()
    {
        var appearance = DocumentAppearances.For("relatorio.pdf.exe");

        Assert.Equal("Aplicação (exe)", appearance.TypeName);
        Assert.Equal("EXE", appearance.Badge);
    }

    [Theory]
    [InlineData("qualquercoisa.qzx", "Ficheiro QZX", "QZX")]
    [InlineData("sem-extensao", "Ficheiro", "?")]
    [InlineData("", "Ficheiro", "?")]
    [InlineData(null, "Ficheiro", "?")]
    public void WhatIsNotRecognisedIsNotInvented(string? fileName, string type, string badge)
    {
        var appearance = DocumentAppearances.For(fileName);

        Assert.Equal(type, appearance.TypeName);
        Assert.Equal(badge, appearance.Badge);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(4096, "4 KB")]
    [InlineData(913408, "892 KB")]
    [InlineData(18707578, "17,84 MB")]
    [InlineData(2254857830, "2,1 GB")]
    public void SizesAreReadableRatherThanExact(long bytes, string expected)
    {
        Assert.Equal(expected, DocumentAppearances.Size(bytes).Replace('.', ','));
    }
}
