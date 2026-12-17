// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Security;

namespace PocketVault.Application.Security;

/// <summary>
/// O `config/security.json` que existia antes de as definições passarem para dentro do cofre
/// (ADR-0014). Só serve para a migração única: ler o que lá está e apagar o ficheiro.
/// </summary>
public interface ILegacySecuritySettingsFile
{
    /// <summary>Devolve as definições do ficheiro antigo, ou <c>null</c> se não existir ou não for legível.</summary>
    AutoLockSettings? Read();

    /// <summary>Apaga o ficheiro antigo. Falhar é aceitável: o cofre já é a fonte.</summary>
    void Delete();
}
