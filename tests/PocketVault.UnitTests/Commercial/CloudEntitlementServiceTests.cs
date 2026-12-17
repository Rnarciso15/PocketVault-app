// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Core.Security;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.UnitTests.Commercial;

public sealed class CloudEntitlementServiceTests
{
    [Fact]
    public async Task Entitlement_expiring_while_source_responds_is_denied_at_evaluation_time()
    {
        var endsAt = new DateTimeOffset(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);
        var clock = new MutableClock(endsAt.AddSeconds(-1));
        var source = new AdvancingSource(clock, endsAt);
        var service = new CloudEntitlementService(source, new EntitlementPolicy(clock), clock);

        var result = await service.EvaluateAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(CloudEntitlementStatus.Expired, result.Status);
        Assert.Equal(endsAt.AddSeconds(1), result.EvaluatedAtUtc);
        Assert.False(result.Allows(CloudCredentialKind.WebCookie, CloudRequestOperation.Read));
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class AdvancingSource(MutableClock clock, DateTimeOffset endsAt) : ICloudEntitlementSource
    {
        public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
        {
            clock.UtcNow = endsAt.AddSeconds(1);
            var entitlement = new EntitlementState(false,
                new CloudSubscriptionPeriod(endsAt.AddDays(-1), endsAt), 1000);
            return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(
                CloudEntitlementStatus.Active, entitlement));
        }
    }
}
