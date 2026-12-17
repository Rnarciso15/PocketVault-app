// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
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
/// O que responde quando ninguém ligou o estado de restauro.
/// </summary>
/// <remarks>
/// Um cofre que nunca passou por um restauro incompleto não tem marca nenhuma, e é isso que
/// isto diz. Existe para que o shell possa ser construído sem a maquinaria de restauro — nos
/// testes de apresentação, e em qualquer arranque em que ela ainda não tenha sido ligada — sem
/// que o aviso passe a ser condicional a alguém se lembrar de o ligar.
/// </remarks>
public sealed class NoRestoreHealth : IRestoreHealthGateway
{
    public Task<VaultRestoreHealth?> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult<VaultRestoreHealth?>(null);
    public Task<VaultRestoreHealth?> RecalculateAsync(CancellationToken cancellationToken = default) => Task.FromResult<VaultRestoreHealth?>(null);
}
