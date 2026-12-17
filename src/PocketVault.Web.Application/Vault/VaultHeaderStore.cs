// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Replica;

namespace PocketVault.Web.Application.Vault;

public enum VaultHeaderImportOutcome
{
    /// <summary>O cofre não tinha cabeçalho e ficou com este.</summary>
    Created,

    /// <summary>Já tinha exatamente este cabeçalho. Importar duas vezes é inofensivo.</summary>
    AlreadyPresent,

    /// <summary>Já tem um cabeçalho <b>diferente</b>. Não se substitui: a chave embrulhada é a do cofre inteiro.</summary>
    Conflict
}

/// <summary>
/// O cabeçalho do cofre (ADR-0036): a chave do cofre embrulhada, o salt e os parâmetros do KDF, tal como o Desktop os
/// escreveu. O servidor guarda-os como bytes e nunca os interpreta nem os valida contra uma password.
/// </summary>
/// <remarks>
/// Só se escreve uma vez, na importação. Mudar a password principal reembrulhava a chave e é uma decisão à parte
/// (fica fora do âmbito do ADR-0036), por isso não há atualização.
/// </remarks>
public interface IVaultHeaderStore
{
    Task<EncryptedVaultHeader?> GetAsync(Guid vaultId, CancellationToken cancellationToken);

    Task<VaultHeaderImportOutcome> ImportAsync(EncryptedVaultHeader header, CancellationToken cancellationToken);

    Task<VaultHeaderImportOutcome> InitializeAsync(EncryptedVaultHeader header, CancellationToken cancellationToken);
}
