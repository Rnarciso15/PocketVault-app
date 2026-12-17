// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Text;
using System.Windows.Input;
using PocketVault.App.Presentation;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Application.Documents;
using PocketVault.Application.Import;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
namespace PocketVault.App;

/// <summary>
/// O que responde quando os documentos não estão ligados.
/// </summary>
/// <remarks>
/// Diz «este cofre não tem documentos ativados» e recusa fazer seja o que for. Não é um cofre
/// sem documentos a fingir que tem: é a página a saber que não há caminho até eles a partir
/// daqui — nos testes de apresentação, e em qualquer arranque em que a maquinaria não esteja
/// ligada.
/// </remarks>
public sealed class NoDocuments : IDocumentGateway
{
    public bool IsActivated => false;
    public Task ActivateAsync(string masterPassword, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task<IReadOnlyList<PocketVault.Core.Documents.DocumentListItem>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PocketVault.Core.Documents.DocumentListItem>>([]);
    public Task<PocketVault.Core.Documents.DocumentMetadata> ImportAsync(string path, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task<IReadOnlyList<PocketVault.Core.Documents.DocumentListItem>> ListForEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => ListAsync(cancellationToken);
    public Task<PocketVault.Core.Documents.DocumentMetadata> ImportForEntryAsync(Guid entryId, string path, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task<PocketVault.Core.Documents.DocumentMetadata> LinkToEntryAsync(PocketVault.Core.Documents.DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task<PocketVault.Core.Documents.DocumentMetadata> UnlinkFromEntryAsync(PocketVault.Core.Documents.DocumentMetadata document, Guid entryId, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task<PocketVault.Core.Documents.DocumentMetadata> ReplaceAsync(PocketVault.Core.Documents.DocumentMetadata document, string path, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task ExportAsync(PocketVault.Core.Documents.DocumentMetadata document, string destination, bool overwrite, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task ReadContentAsync(PocketVault.Core.Documents.DocumentMetadata document, Stream destination, IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public Task<PocketVault.Application.Documents.TemporaryOpening> OpenOutsideAsync(PocketVault.Core.Documents.DocumentMetadata document, CancellationToken cancellationToken = default) => throw new VaultLockedException();
    public IReadOnlyList<PocketVault.Application.Documents.TemporaryOpening> PendingOpenings => [];
    public PocketVault.Application.Documents.TemporaryOpenSweep SweepTemporaryOpenings() => new(0, 0);
    public Task<PocketVault.Core.Documents.DocumentSweepReport> SweepOrphansAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(PocketVault.Core.Documents.DocumentSweepReport.Empty);
    public Task<PocketVault.Core.Documents.DocumentDeletion> DeleteAsync(PocketVault.Core.Documents.DocumentMetadata document, CancellationToken cancellationToken = default) => throw new VaultLockedException();
}
