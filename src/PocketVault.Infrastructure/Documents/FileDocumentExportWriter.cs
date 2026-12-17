// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Vaults;
using PocketVault.Core.Documents;

namespace PocketVault.Infrastructure.Documents;

public sealed class FileDocumentExportWriter : IDocumentExportWriter
{
    public async Task WriteAsync(string destinationPath, bool overwrite, Func<Stream, Task> write, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(write);

        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination) ?? throw new ArgumentException("O destino não é um caminho válido.", nameof(destinationPath));
        if (!overwrite && File.Exists(destination))
            throw new DocumentExportConflictException(destination);
        Directory.CreateDirectory(directory);

        // Ao lado do destino, não em `%TEMP%`: evita copiar de volume e plaintext numa pasta que ninguém escolheu.
        var partial = Path.Combine(directory, $".{Path.GetFileName(destination)}.pvexport");
        try
        {
            var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
            await using (output.ConfigureAwait(false))
            {
                await write(output).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partial, destination, overwrite);
        }
        catch
        {
            TryDeleteFile(partial);
            throw;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
