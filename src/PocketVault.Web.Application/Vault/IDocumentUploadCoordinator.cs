// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Vault;

/// <summary>Serializa operações do mesmo upload entre processos e instâncias do servidor.</summary>
public interface IDocumentUploadCoordinator
{
    Task<IDocumentUploadLease> AcquireAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken);
}

/// <summary>
/// Garantia exclusiva sobre um upload, com expiração (ADR-0076). <see cref="LeaseLost"/> é cancelado quando a garantia
/// deixa de existir (renovação falhada ou expirada); <see cref="EnsureHeldAsync"/> confirma-a no servidor antes de um
/// passo irreversível e lança <see cref="DocumentUploadLeaseLostException"/> se já não for detida.
/// </summary>
public interface IDocumentUploadLease : IAsyncDisposable
{
    CancellationToken LeaseLost { get; }

    Task EnsureHeldAsync(CancellationToken cancellationToken);
}

/// <summary>A garantia exclusiva do upload expirou ou foi tomada por outra instância; a operação não continua.</summary>
public sealed class DocumentUploadLeaseLostException() : Exception("The document upload lease is no longer held.");
