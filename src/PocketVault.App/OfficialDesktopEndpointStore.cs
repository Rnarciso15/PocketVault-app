// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Vaults;

namespace PocketVault.App;

internal sealed class OfficialDesktopEndpointStore : IDesktopServerEndpointStore
{
    internal static Uri Origin { get; } = new("https://www.pocketvault.pt/");
    private static readonly DesktopServerEndpoint Endpoint = new(Origin);

    public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<DesktopServerEndpoint?>(Endpoint);
    }

    public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("A edição oficial usa o servidor do PocketVault.");
}
