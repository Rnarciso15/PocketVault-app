// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Windows.Data;

// WinForms está referenciado por causa do ícone da bandeja, e traz este nome. O apelido escolhe System.IO uma vez.
using Path = System.IO.Path;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Como um documento se apresenta num cartão: o nome do tipo e o selo.</summary>
public sealed record DocumentAppearance(string TypeName, string Badge);

/// <summary>
/// Traduz um nome de ficheiro para o que o cartão mostra. É apresentação e nada mais: se um ficheiro pode ser aberto fora
/// decide-o a <see cref="PocketVault.Core.Documents.ShellExecutePolicy"/>. Usa a última extensão, como a política
/// (`relatorio.pdf.exe` é um executável); o que não se reconhece fica «Ficheiro» com a extensão no selo.
/// </summary>
public static class DocumentAppearances
{
    private static readonly Dictionary<string, DocumentAppearance> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new("DocumentAppearance_TipoDocumentoPDF", "PDF"),
        [".doc"] = new("DocumentAppearance_TipoDocumentoWordAntigo", "W"),
        [".docx"] = new("DocumentAppearance_TipoDocumentoWord", "W"),
        [".xls"] = new("DocumentAppearance_TipoFolhaDeCalculoAntiga", "X"),
        [".xlsx"] = new("DocumentAppearance_TipoFolhaDeCalculoExcel", "X"),
        [".csv"] = new("DocumentAppearance_TipoValoresSeparadosPorVirgulas", "CSV"),
        [".ppt"] = new("DocumentAppearance_TipoApresentacaoAntiga", "P"),
        [".pptx"] = new("DocumentAppearance_TipoApresentacaoPowerPoint", "P"),
        [".txt"] = new("DocumentAppearance_TipoDocumentoDeTexto", "TXT"),
        [".md"] = new("DocumentAppearance_TipoMarkdown", "MD"),
        [".rtf"] = new("DocumentAppearance_TipoTextoFormatado", "RTF"),
        [".jpg"] = new("DocumentAppearance_TipoImagemJPG", "JPG"),
        [".jpeg"] = new("DocumentAppearance_TipoImagemJPG", "JPG"),
        [".png"] = new("DocumentAppearance_TipoImagemPNG", "PNG"),
        [".gif"] = new("DocumentAppearance_TipoImagemGIF", "GIF"),
        [".bmp"] = new("DocumentAppearance_TipoImagemBMP", "BMP"),
        [".webp"] = new("DocumentAppearance_TipoImagemWebP", "WEBP"),
        [".zip"] = new("DocumentAppearance_TipoFicheiroComprimido", "ZIP"),
        [".7z"] = new("DocumentAppearance_TipoFicheiroComprimido", "7Z"),
        [".rar"] = new("DocumentAppearance_TipoFicheiroComprimido", "RAR"),
        [".mp3"] = new("DocumentAppearance_TipoAudioMP3", "MP3"),
        [".wav"] = new("DocumentAppearance_TipoAudioWAV", "WAV"),
        [".mp4"] = new("DocumentAppearance_TipoVideoMP4", "MP4"),
        [".json"] = new("DocumentAppearance_TipoFicheiroJSON", "JSON"),
        [".xml"] = new("DocumentAppearance_TipoFicheiroXML", "XML"),
        [".py"] = new("DocumentAppearance_TipoFicheiroPython", "PY"),
        [".cs"] = new("DocumentAppearance_TipoFicheiroC", "C#"),
        [".sql"] = new("DocumentAppearance_TipoConsultaSQL", "SQL"),
        [".ps1"] = new("DocumentAppearance_TipoGuiaoPowerShell", "PS1"),
        [".exe"] = new("DocumentAppearance_TipoAplicacaoExe", "EXE"),
        [".msi"] = new("DocumentAppearance_TipoInstalador", "MSI"),
        [".key"] = new("DocumentAppearance_TipoFicheiroDeChave", "KEY"),
        [".pem"] = new("DocumentAppearance_TipoCertificadoOuChave", "PEM"),
        [".pfx"] = new("DocumentAppearance_TipoCertificadoComChave", "PFX")
    };

    public static DocumentAppearance For(string? fileName)
    {
        var extension = Path.GetExtension(fileName ?? "");
        if (extension.Length > 1 && Known.TryGetValue(extension, out var known)) return known with { TypeName = Loc.Get(known.TypeName) };
        return extension.Length > 1
            ? new DocumentAppearance(Loc.Get("DocumentAppearance_Ficheiro") + extension.TrimStart('.').ToUpperInvariant(), extension.TrimStart('.').ToUpperInvariant())
            : new DocumentAppearance(Loc.Get("DocumentAppearance_Ficheiro2"), "?");
    }

    /// <summary>Tamanho como se lê em voz alta, não em bytes («17,84 MB»); o número exato fica nos limites e manifestos.</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 0 => "—",
        < 1024 => $"{bytes} B",
        < 1024L * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.##} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB"
    };
}

/// <summary>Liga o nome do ficheiro a uma face do <see cref="DocumentAppearance"/> (parâmetro <c>tipo</c> ou <c>selo</c>); o que não for reconhecido devolve vazio.</summary>
public sealed class DocumentFacetConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var appearance = DocumentAppearances.For(value as string);
        return (parameter as string) switch
        {
            "tipo" => appearance.TypeName,
            "selo" => appearance.Badge,
            _ => ""
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("A aparência de um documento não se lê ao contrário.");
}

/// <summary>Bytes para o que cabe num cartão.</summary>
public sealed class ByteSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is long bytes ? DocumentAppearances.Size(bytes) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>O estado de um documento por palavras, em português (e não o nome do valor da enumeração).</summary>
public sealed class AvailabilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PocketVault.Core.Documents.DocumentAvailability availability
            ? availability switch
            {
                PocketVault.Core.Documents.DocumentAvailability.Missing => Loc.Get("EntryEditor_FicheiroEmFalta"),
                PocketVault.Core.Documents.DocumentAvailability.Truncated => Loc.Get("EntryEditor_FicheiroIncompleto"),
                PocketVault.Core.Documents.DocumentAvailability.Unreadable => Loc.Get("DocumentAppearance_NaoFoiPossivelLer"),
                _ => ""
            }
            : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
