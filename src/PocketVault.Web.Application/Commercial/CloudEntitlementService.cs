// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Core.Security;

namespace PocketVault.Web.Application.Commercial;

/// <summary>Avalia o direito Cloud por conta em cada pedido e falha fechado perante estado desconhecido ou erro.</summary>
public sealed class CloudEntitlementService(
    ICloudEntitlementSource source,
    EntitlementPolicy policy,
    IClock clock)
{
    public async Task<CloudEntitlementEvaluation> EvaluateAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty)
            return new CloudEntitlementEvaluation(CloudEntitlementStatus.Unknown, 0, clock.UtcNow);

        CloudEntitlementSnapshot? snapshot;
        try
        {
            snapshot = await source.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new CloudEntitlementEvaluation(CloudEntitlementStatus.Unavailable, 0, clock.UtcNow);
        }

        var now = clock.UtcNow;
        if (snapshot is null)
            return new CloudEntitlementEvaluation(CloudEntitlementStatus.Unknown, 0, now);
        if (snapshot.Status != CloudEntitlementStatus.Active)
            return new CloudEntitlementEvaluation(snapshot.Status, 0, now);
        if (snapshot.Entitlement is null)
            return new CloudEntitlementEvaluation(CloudEntitlementStatus.Unknown, 0, now);

        var decision = policy.Evaluate(snapshot.Entitlement, now);
        if (!decision.CloudSubscriptionActive)
            return new CloudEntitlementEvaluation(CloudEntitlementStatus.Expired, 0, decision.EvaluatedAtUtc);

        return new CloudEntitlementEvaluation(CloudEntitlementStatus.Active, decision.CloudStorageQuota, decision.EvaluatedAtUtc);
    }
}
