// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Windows;

namespace PocketVault.App.Presentation;

/// <summary>
/// A integração ausente: não lê o perfil do utilizador, não escreve, não oferece nada.
/// </summary>
/// <remarks>
/// É o que o shell usa quando ninguém lhe entrega uma integração real — em testes, sobretudo.
/// Podia lá estar a implementação verdadeira em modo de leitura, mas mesmo <c>Inspect</c> iria
/// ler <c>%LocalAppData%</c> da máquina onde os testes correm, e um teste que observa o
/// computador de quem o corre não é um teste. Declinada é também a resposta segura: nada
/// aparece, nada é criado.
/// </remarks>
public sealed class DisabledWindowsIntegration : IWindowsIntegration
{
 private static readonly IntegrationOutcome Unavailable = new(false, "A integração com o Windows não está disponível.");

 public IntegrationStatus Inspect() => new(IntegrationDecision.Declined);
 public IntegrationState? ReadState() => null;
 public Task<IntegrationOutcome> ApplyAsync(IntegrationRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Unavailable);
 public Task<IntegrationOutcome> RepairAsync(CancellationToken cancellationToken = default) => Task.FromResult(Unavailable);
 public Task<IntegrationOutcome> RemoveAsync(CancellationToken cancellationToken = default) => Task.FromResult(Unavailable);
 public Task<IntegrationOutcome> DeclineAsync(CancellationToken cancellationToken = default) => Task.FromResult(Unavailable);
}
