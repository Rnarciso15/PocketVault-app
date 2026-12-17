// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Quotas;

namespace PocketVault.Web.Application.Commercial;

/// <summary>
/// O PocketVault Cloud é gratuito: qualquer conta já autenticada e com email confirmado (verificado pelo chamador) tem acesso, sujeita
/// apenas à quota técnica de armazenamento. Não consulta subscrições, Stripe nem planos. Não substitui autenticação, MFA, sessão
/// nem o isolamento por cofre, que continuam a decidir antes desta fonte. Peça transitória: sai com a remoção do modelo de direitos.
/// </summary>
public sealed class FreeCloudEntitlementSource(CloudTechnicalQuotas quotas) : ICloudEntitlementSource
{
    // Período aberto: o serviço avalia-o com a política existente sem tocar no contrato.
    private static readonly CloudSubscriptionPeriod OpenEnded = new(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue.AddDays(-365));

    private readonly long _quotaBytes = (quotas ?? throw new ArgumentNullException(nameof(quotas))).Validate().StorageBytesPerAccount;

    public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty)
            return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Unknown));
        return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(
            CloudEntitlementStatus.Active, new EntitlementState(true, OpenEnded, _quotaBytes)));
    }
}
