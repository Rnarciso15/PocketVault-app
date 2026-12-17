// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Windows.Data;

// WinForms está referenciado por causa do ícone da bandeja, e traz este nome. O apelido escolhe System.IO uma vez.
using Path = System.IO.Path;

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
        [".pdf"] = new("Documento PDF", "PDF"),
        [".doc"] = new("Documento Word (antigo)", "W"),
        [".docx"] = new("Documento Word", "W"),
        [".xls"] = new("Folha de cálculo (antiga)", "X"),
        [".xlsx"] = new("Folha de cálculo Excel", "X"),
        [".csv"] = new("Valores separados por vírgulas", "CSV"),
        [".ppt"] = new("Apresentação (antiga)", "P"),
        [".pptx"] = new("Apresentação PowerPoint", "P"),
        [".txt"] = new("Documento de texto", "TXT"),
        [".md"] = new("Markdown", "MD"),
        [".rtf"] = new("Texto formatado", "RTF"),
        [".jpg"] = new("Imagem JPG", "JPG"),
        [".jpeg"] = new("Imagem JPG", "JPG"),
        [".png"] = new("Imagem PNG", "PNG"),
        [".gif"] = new("Imagem GIF", "GIF"),
        [".bmp"] = new("Imagem BMP", "BMP"),
        [".webp"] = new("Imagem WebP", "WEBP"),
        [".zip"] = new("Ficheiro comprimido", "ZIP"),
        [".7z"] = new("Ficheiro comprimido", "7Z"),
        [".rar"] = new("Ficheiro comprimido", "RAR"),
        [".mp3"] = new("Áudio MP3", "MP3"),
        [".wav"] = new("Áudio WAV", "WAV"),
        [".mp4"] = new("Vídeo MP4", "MP4"),
        [".json"] = new("Ficheiro JSON", "JSON"),
        [".xml"] = new("Ficheiro XML", "XML"),
        [".py"] = new("Ficheiro Python", "PY"),
        [".cs"] = new("Ficheiro C#", "C#"),
        [".sql"] = new("Consulta SQL", "SQL"),
        [".ps1"] = new("Guião PowerShell", "PS1"),
        [".exe"] = new("Aplicação (exe)", "EXE"),
        [".msi"] = new("Instalador", "MSI"),
        [".key"] = new("Ficheiro de chave", "KEY"),
        [".pem"] = new("Certificado ou chave", "PEM"),
        [".pfx"] = new("Certificado com chave", "PFX")
    };

    public static DocumentAppearance For(string? fileName)
    {
        var extension = Path.GetExtension(fileName ?? "");
        if (extension.Length > 1 && Known.TryGetValue(extension, out var known)) return known;
        return extension.Length > 1
            ? new DocumentAppearance("Ficheiro " + extension.TrimStart('.').ToUpperInvariant(), extension.TrimStart('.').ToUpperInvariant())
            : new DocumentAppearance("Ficheiro", "?");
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
                PocketVault.Core.Documents.DocumentAvailability.Missing => "Ficheiro em falta",
                PocketVault.Core.Documents.DocumentAvailability.Truncated => "Ficheiro incompleto",
                PocketVault.Core.Documents.DocumentAvailability.Unreadable => "Não foi possível ler",
                _ => ""
            }
            : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
