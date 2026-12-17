// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Replica;

namespace PocketVault.Web.Hosting;

/// <summary>
/// De onde vem a identidade do cofre deste servidor. A réplica cifrada importada é a fonte quando existe:
/// o navegador nunca escolhe o cofre, e uma configuração que discorde da réplica não arranca.
/// </summary>
internal static class WebAccountSetup
{
    public static Guid ResolveInitialVaultId(IConfiguration configuration, IHostEnvironment environment)
    {
        // The section keeps the name it had when it held the passkey's relying party; the deployment files already use it.
        var account = configuration.GetSection(WebAccountConfiguration.SectionName).Get<WebAccountConfiguration>()
            ?? new WebAccountConfiguration();
        var configuredInitialVaultId = configuration["PocketVault:WebAuthn:InitialVaultId"];
        if (!string.IsNullOrWhiteSpace(configuredInitialVaultId))
            account = account with { InitialVaultId = configuredInitialVaultId };

        var replicaPath = configuration["VaultReplica:Path"];
        if (!string.IsNullOrWhiteSpace(replicaPath) && !EncryptedVaultReplicaPath.TryResolve(replicaPath, out _))
            throw new InvalidOperationException("PocketVault Web development vault identity configuration is invalid.");
        if (EncryptedVaultReplicaPath.TryResolve(replicaPath, out _))
        {
            // The imported ciphertext is the deployment's identity source. The browser never chooses it.
            var replicaVaultId = DevelopmentVaultIdentity.RequireConfiguredReplicaVaultId(replicaPath);
            if (!string.IsNullOrWhiteSpace(account.InitialVaultId) && account.RequireInitialVaultId() != replicaVaultId)
                throw new InvalidOperationException("PocketVault Web vault identity configuration is invalid.");
            account = account with { InitialVaultId = replicaVaultId.ToString("D") };
        }

        account.Validate(environment.IsProduction(), configuration["AllowedHosts"] ?? string.Empty);
        return account.ResolveInitialVaultId(environment.IsDevelopment());
    }
}
