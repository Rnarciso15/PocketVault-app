// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Application.Vaults;
using PocketVault.Core.Notes;

namespace PocketVault.Application.Notes;

/// <summary>Exporta Markdown por ação explícita, sem modificar o cofre ou consultar a licença.</summary>
public sealed class NoteExportService
{
    private readonly IDocumentExportWriter _writer;

    public NoteExportService(IDocumentExportWriter writer) =>
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));

    public async Task ExportAsync(Note note, string destinationPath, bool overwrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        cancellationToken.ThrowIfCancellationRequested();
        // Rascunhos ainda sem ID podem ser recuperados; o limite de texto também se aplica a eles.
        if (note.Content is null || note.Content.Length > Note.MaximumContentLength)
            throw new NoteFormatException("O conteúdo da nota não é válido para exportação.");

        var plaintext = Encoding.UTF8.GetBytes(note.Content);
        try
        {
            await _writer.WriteAsync(destinationPath, overwrite,
                stream => stream.WriteAsync(plaintext.AsMemory(), cancellationToken).AsTask(), cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    /// <summary>
    /// Exporta a nota como HTML estático e autocontido (<see cref="NoteHtmlExport"/>): sem scripts, texto
    /// escapado, imagens só como <c>data:</c> e só se <paramref name="images"/> for passado (depois de a
    /// pessoa confirmar). Gerado localmente; nada sai da máquina.
    /// </summary>
    public async Task ExportHtmlAsync(Note note, string destinationPath, bool overwrite,
        Func<string, NoteHtmlImage?>? images = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        cancellationToken.ThrowIfCancellationRequested();
        if (note.Content is null || note.Content.Length > Note.MaximumContentLength)
            throw new NoteFormatException("O conteúdo da nota não é válido para exportação.");

        var plaintext = Encoding.UTF8.GetBytes(NoteHtmlExport.Render(note.Title, note.Content, images));
        try
        {
            await _writer.WriteAsync(destinationPath, overwrite,
                stream => stream.WriteAsync(plaintext.AsMemory(), cancellationToken).AsTask(), cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }
}
