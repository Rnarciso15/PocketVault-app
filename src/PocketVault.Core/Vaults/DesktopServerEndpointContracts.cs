// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Vaults;

/// <summary>Endereço público, não secreto, do único PocketVault Server escolhido pelo utilizador.</summary>
public sealed record DesktopServerEndpoint(Uri Address);

/// <summary>Configuração portátil do endpoint, separada do cofre e de toda a credencial.</summary>
public interface IDesktopServerEndpointStore
{
    Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default);
}
