// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Licensing;

/// <summary>Direitos independentes já validados pela autoridade de licenciamento.</summary>
/// <remarks>
/// Não constitui prova de licença. Não construir a partir de flags/claims não validados do cliente.
/// A quota é um dado atribuído em bytes, não uma fonte de autorização nem um preço.
/// </remarks>
public sealed record EntitlementState
{
    public EntitlementState(bool localPremiumLifetime, CloudSubscriptionPeriod? cloudSubscription, long cloudStorageQuota)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cloudStorageQuota);
        LocalPremiumLifetime = localPremiumLifetime;
        CloudSubscription = cloudSubscription;
        CloudStorageQuota = cloudStorageQuota;
    }

    public bool LocalPremiumLifetime { get; }
    public CloudSubscriptionPeriod? CloudSubscription { get; }
    public long CloudStorageQuota { get; }
}
