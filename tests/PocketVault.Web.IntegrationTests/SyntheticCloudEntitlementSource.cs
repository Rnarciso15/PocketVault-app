// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.IntegrationTests;

internal sealed class SyntheticCloudEntitlementSource(CloudEntitlementStatus status = CloudEntitlementStatus.Active)
    : ICloudEntitlementSource
{
    public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var period = status == CloudEntitlementStatus.Active
            ? new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1))
            : null;
        return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(
            status, status == CloudEntitlementStatus.Active ? new EntitlementState(false, period, 1_000_000) : null));
    }
}
