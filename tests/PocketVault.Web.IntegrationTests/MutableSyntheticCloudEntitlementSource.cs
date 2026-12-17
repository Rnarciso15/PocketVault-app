// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.IntegrationTests;

internal sealed class MutableSyntheticCloudEntitlementSource : ICloudEntitlementSource
{
    public CloudEntitlementStatus Status { get; set; } = CloudEntitlementStatus.Unknown;
    public bool ReturnNull { get; set; }
    public bool ReturnActiveWithoutEntitlement { get; set; }
    public bool ReturnExpiredActiveEntitlement { get; set; }
    public bool Throw { get; set; }
    public Guid? EntitledAccountId { get; set; }
    public int CallCount { get; private set; }

    public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
    {
        CallCount++;
        cancellationToken.ThrowIfCancellationRequested();
        if (Throw) throw new InvalidOperationException("Synthetic entitlement source failure.");
        if (EntitledAccountId is Guid entitledAccountId && entitledAccountId != accountId)
            return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Unknown));
        if (ReturnNull) return Task.FromResult<CloudEntitlementSnapshot?>(null);
        var now = DateTimeOffset.UtcNow;
        var period = Status == CloudEntitlementStatus.Active
            ? ReturnExpiredActiveEntitlement
                ? new CloudSubscriptionPeriod(now.AddDays(-2), now.AddDays(-1))
                : new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1))
            : null;
        return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(Status,
            Status == CloudEntitlementStatus.Active && !ReturnActiveWithoutEntitlement
                ? new EntitlementState(false, period, 1_000_000)
                : null));
    }
}
