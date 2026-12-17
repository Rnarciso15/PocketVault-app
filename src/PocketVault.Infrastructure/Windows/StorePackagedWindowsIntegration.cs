// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Windows;

namespace PocketVault.Infrastructure.Windows;

/// <summary>
/// Integração com o Windows quando a aplicação está instalada como pacote MSIX da Microsoft Store.
/// </summary>
/// <remarks>
/// O Menu Iniciar, o ícone e a desinstalação são do pacote; criar atalhos para a pasta do pacote deixaria atalhos
/// partidos a cada atualização. Esta implementação nunca escreve ficheiros nem atalhos e nunca convida a integrar.
/// </remarks>
public sealed class StorePackagedWindowsIntegration : IWindowsIntegration
{
    public const string ManagedMessage = "Instalado pela Microsoft Store: o Menu Iniciar e as atualizações são geridos pelo Windows.";

    public IntegrationStatus Inspect() => new(IntegrationDecision.Declined, "gerido pelo pacote da Microsoft Store");
    public IntegrationState? ReadState() => null;
    public Task<IntegrationOutcome> ApplyAsync(IntegrationRequest request, CancellationToken cancellationToken = default) => Refuse();
    public Task<IntegrationOutcome> RepairAsync(CancellationToken cancellationToken = default) => Refuse();
    public Task<IntegrationOutcome> RemoveAsync(CancellationToken cancellationToken = default) => Refuse();
    public Task<IntegrationOutcome> DeclineAsync(CancellationToken cancellationToken = default) => Refuse();

    private static Task<IntegrationOutcome> Refuse() => Task.FromResult(new IntegrationOutcome(false, ManagedMessage));
}
