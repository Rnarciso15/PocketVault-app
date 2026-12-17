// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;

namespace PocketVault.Application.Vaults;

/// <summary>
/// A marca de restauro incompleto: mostrá-la, e deixá-la ir quando deixar de ser verdade.
/// </summary>
/// <remarks>
/// Corre ao desbloquear e <b>recalcula</b> a marca. Uma entrada só sai da lista se o conteúdo
/// apareceu (outro restauro, reimportação) ou o documento deixou de existir no cofre; vazia, a
/// marca é removida. <b>Não há «dispensar».</b> Só escreve quando algo mudou.
/// </remarks>
public sealed class VaultRestoreHealthService
{
    private readonly VaultPrivateMetadataStore _metadata;
    private readonly IVaultDocumentService _documents;
    private readonly IDocumentContentStore _store;

    public VaultRestoreHealthService(VaultPrivateMetadataStore metadata, IVaultDocumentService documents, IDocumentContentStore store)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>O que se sabe agora sobre o último restauro incompleto, ou nada se não houver.</summary>
    public async Task<VaultRestoreHealth?> ReadAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        access.ThrowIfRevoked();

        // `access.VaultKey` é um span e não atravessa um `await`: copia-se e zera-se sempre.
        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var metadata = await _metadata.ReadAsync(access.Header, vaultKey, cancellationToken).ConfigureAwait(false);
            return metadata.RestoreHealth;
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }

    public async Task<VaultRestoreHealth?> RecalculateAsync(VaultAccess access, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        access.ThrowIfRevoked();

        var vaultKey = access.VaultKey.ToArray();
        try
        {
            var metadata = await _metadata.ReadAsync(access.Header, vaultKey, cancellationToken).ConfigureAwait(false);
            var health = metadata.RestoreHealth;
            if (health is null || health.MissingDocuments.Count == 0)
            {
                // Uma marca vazia gravada por engano também é uma incoerência, e sai pela mesma via.
                if (health is not null)
                    await _metadata.WriteAsync(access.Header, vaultKey, metadata with { RestoreHealth = null }, cancellationToken).ConfigureAwait(false);
                return null;
            }

            var present = (await _documents.ReadAllAsync(access, cancellationToken).ConfigureAwait(false))
                .Select(document => document.DocumentId).ToHashSet();

            var remaining = health.MissingDocuments
                .Where(missing => present.Contains(missing.DocumentId) && !_store.Exists(missing.ContentId))
                .ToList();

            if (remaining.Count == health.MissingDocuments.Count) return health;      // nada mudou, nada se escreve

            var updated = remaining.Count == 0 ? null : health with { Missing = remaining };
            await _metadata.WriteAsync(access.Header, vaultKey, metadata with { RestoreHealth = updated }, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally { CryptographicOperations.ZeroMemory(vaultKey); }
    }
}
