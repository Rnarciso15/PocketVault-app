// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

public sealed partial class VaultDocumentService
{
    public async Task<int> UnlinkEntryAsync(VaultAccess access, Guid entryId, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);
        if (entryId == Guid.Empty) throw new VaultFormatException("The entry identifier is invalid.");
        if (header.SchemaVersion < VaultHeaderContextCodec.DocumentsSchemaVersion) return 0;

        var touched = 0;
        foreach (var document in await ReadAllAsync(access, cancellationToken).ConfigureAwait(false))
        {
            if (!document.Links.Contains(entryId)) continue;
            var trimmed = document with { LinkedEntryIds = [.. document.Links.Where(id => id != entryId)] };

            // Reescreve a linha de metadados e mais nada. O conteúdo de um documento não pertence
            // à entrada que lhe apontava: um documento com zero ligações é um documento normal.
            await UpdateAsync(access, trimmed, cancellationToken).ConfigureAwait(false);
            touched++;
        }
        return touched;
    }

    public async Task<DocumentSweepReport> SweepOrphansAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        var header = ValidateAccess(access);

        // Um cofre sem o esquema dos documentos não tem onde dizer o que referencia, e varrer
        // sem essa lista seria apagar tudo. Se um `data/documents/` sobreviveu a um restauro
        // para um cofre antigo, fica onde está — perder espaço é melhor do que adivinhar.
        RequireDocumentsSchema(header);

        var referenced = await SnapshotReferencesAsync(access, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        access.ThrowIfRevoked();
        return _store.SweepOrphans(referenced);
    }

    /// <summary>Apaga um conteúdo e diz se conseguiu. Não lança: o varrimento é a rede de segurança.</summary>
    private bool TryRemoveContent(Guid contentId)
    {
        try { return _store.Delete(contentId); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
