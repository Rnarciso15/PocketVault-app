// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Core.Security;

namespace PocketVault.UnitTests.Licensing;

public sealed class EntitlementPolicyTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddDays(31);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void LifetimeAndCloudAreIndependent(bool lifetime, bool cloud)
    {
        var state = new EntitlementState(lifetime, cloud ? new CloudSubscriptionPeriod(Start, End) : null, 1234);
        var decision = Evaluate(state, Start);

        Assert.Equal(lifetime, decision.LocalPremiumLifetime);
        Assert.Equal(cloud, decision.CloudSubscriptionActive);
        Assert.Equal(lifetime || cloud, decision.CanCreateOrEditLocalPremium);
        Assert.Equal(cloud, decision.CanAccessWeb);
        Assert.Equal(cloud, decision.CanSynchronizeCloud);
        Assert.Equal(cloud ? 1234 : 0, decision.CloudStorageQuota);
        Assert.False(decision.CanRecoverCloudData);
        Assert.True(decision.CanManageLocalPasswords);
        Assert.True(decision.CanReadExistingLocalData);
        Assert.True(decision.CanExportExistingLocalData);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void CloudStartsInclusivelyAtTheFirstInstant(long ticksFromStart, bool active)
    {
        var result = Evaluate(new(false, new(Start, End), 500), Start.AddTicks(ticksFromStart));
        Assert.Equal(active, result.CloudSubscriptionActive);
        Assert.Equal(active, result.CanCreateOrEditLocalPremium);
        Assert.False(result.CanRecoverCloudData);
    }

    [Theory]
    [InlineData(-1, true, false)]
    [InlineData(0, false, true)]
    [InlineData(1, false, true)]
    public void CloudExpiresAtTheExclusiveEnd(long ticksFromEnd, bool active, bool recovery)
    {
        var result = Evaluate(new(false, new(Start, End), 500), End.AddTicks(ticksFromEnd));
        Assert.Equal(active, result.CloudSubscriptionActive);
        Assert.Equal(active, result.CanAccessWeb);
        Assert.Equal(active, result.CanSynchronizeCloud);
        Assert.Equal(active, result.CanCreateOrEditLocalPremium);
        Assert.Equal(active ? 500 : 0, result.CloudStorageQuota);
        Assert.Equal(recovery, result.CanRecoverCloudData);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void RecoveryEndsExactlyThirtyDaysAfterExpiry(long ticksFromBoundary, bool allowed)
    {
        var result = Evaluate(new(false, new(Start, End), 500), End.AddDays(30).AddTicks(ticksFromBoundary));
        Assert.Equal(allowed, result.CanRecoverCloudData);
        Assert.False(result.CanAccessWeb);
        Assert.False(result.CanSynchronizeCloud);
        Assert.False(result.CanCreateOrEditLocalPremium);
        Assert.True(result.CanReadExistingLocalData);
        Assert.True(result.CanExportExistingLocalData);
    }

    [Fact]
    public void InjectedClockDrivesExpiryRecoveryAndRenewalWithoutRevokingLifetime()
    {
        var clock = new ManualClock { UtcNow = Start };
        var policy = new EntitlementPolicy(clock);
        var state = new EntitlementState(true, new(Start, End), 9876);
        Assert.True(policy.Evaluate(state).CloudSubscriptionActive);

        clock.UtcNow = End;
        var expired = policy.Evaluate(state);
        Assert.True(expired.LocalPremiumLifetime);
        Assert.True(expired.CanCreateOrEditLocalPremium);
        Assert.True(expired.CanRecoverCloudData);
        Assert.False(expired.CanAccessWeb);

        clock.UtcNow = End.AddDays(30);
        Assert.False(policy.Evaluate(state).CanRecoverCloudData);
        Assert.True(policy.Evaluate(state).CanCreateOrEditLocalPremium);

        var renewed = new EntitlementState(true, new(End, End.AddDays(365)), 9876);
        Assert.True(policy.Evaluate(renewed).CloudSubscriptionActive);
        Assert.False(policy.Evaluate(renewed).CanRecoverCloudData);
        Assert.True(policy.Evaluate(renewed).LocalPremiumLifetime);
        Assert.Equal(Start, state.CloudSubscription!.StartsAtUtc);
        Assert.Equal(End, state.CloudSubscription.EndsAtUtc);
    }

    [Fact]
    public void ExpiredCloudWithoutLifetimeReturnsToReadAndExportOnlyPremium()
    {
        var state = new EntitlementState(false, new(Start, End), 500);
        var result = Evaluate(state, End);
        Assert.False(result.LocalPremiumLifetime);
        Assert.False(result.CanCreateOrEditLocalPremium);
        Assert.True(result.CanManageLocalPasswords);
        Assert.True(result.CanReadExistingLocalData);
        Assert.True(result.CanExportExistingLocalData);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1000000000)]
    [InlineData(long.MaxValue)]
    public void ConfiguredQuotaNeverGrantsCloudOrLifetime(long quota)
    {
        var free = Evaluate(new(false, null, quota), Start);
        Assert.False(free.CloudSubscriptionActive);
        Assert.False(free.LocalPremiumLifetime);
        Assert.False(free.CanAccessWeb);
        Assert.False(free.CanCreateOrEditLocalPremium);
        Assert.Equal(0, free.CloudStorageQuota);

        var cloud = Evaluate(new(false, new(Start, End), quota), Start);
        Assert.True(cloud.CanAccessWeb);
        Assert.False(cloud.LocalPremiumLifetime);
        Assert.Equal(quota, cloud.CloudStorageQuota);
    }

    [Fact]
    public void OffsetsAreNormalizedWithoutChangingTheInstant()
    {
        var offset = TimeSpan.FromHours(5);
        var period = new CloudSubscriptionPeriod(Start.ToOffset(offset), End.ToOffset(offset));
        var result = Evaluate(new(false, period, 1), Start.ToOffset(TimeSpan.FromHours(-7)));
        Assert.Equal(TimeSpan.Zero, period.StartsAtUtc.Offset);
        Assert.Equal(TimeSpan.Zero, period.EndsAtUtc.Offset);
        Assert.Equal(Start, period.StartsAtUtc);
        Assert.Equal(End, period.EndsAtUtc);
        Assert.Equal(Start, result.EvaluatedAtUtc);
        Assert.Equal(TimeSpan.Zero, result.EvaluatedAtUtc.Offset);
        Assert.True(result.CloudSubscriptionActive);
    }

    [Fact]
    public void RecoveryNearMaximumDateDoesNotOverflow()
    {
        var end = DateTimeOffset.MaxValue.AddTicks(-1);
        var result = Evaluate(new(false, new(end.AddDays(-1), end), 1), DateTimeOffset.MaxValue);
        Assert.True(result.CanRecoverCloudData);
        Assert.False(result.CloudSubscriptionActive);
    }

    [Fact]
    public void FullRepresentablePeriodAndMinimumDateAreSupported()
    {
        var state = new EntitlementState(false, new(DateTimeOffset.MinValue, DateTimeOffset.MaxValue), 1);
        Assert.True(Evaluate(state, DateTimeOffset.MinValue).CloudSubscriptionActive);
        Assert.True(Evaluate(state, DateTimeOffset.MaxValue).CanRecoverCloudData);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void EmptyOrReversedPeriodsAreRejected(int durationTicks)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CloudSubscriptionPeriod(Start, Start.AddTicks(durationTicks)));
    }

    [Fact]
    public void NegativeQuotaIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EntitlementState(false, null, -1));
    }

    [Fact]
    public void NullStateAndClockAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => new EntitlementPolicy(null!));
        Assert.Throws<ArgumentNullException>(() => new EntitlementPolicy(new ManualClock()).Evaluate(null!));
    }

    [Fact]
    public void PolicyReadsClockOncePerDecision()
    {
        var clock = new CountingClock(Start);
        var result = new EntitlementPolicy(clock).Evaluate(new(false, new(Start, End), 1));
        Assert.Equal(1, clock.Reads);
        Assert.Equal(Start, result.EvaluatedAtUtc);
    }

    [Fact]
    public void ExplicitInstantIsDeterministicAndDoesNotReadClock()
    {
        var clock = new CountingClock(End.AddDays(40));
        var policy = new EntitlementPolicy(clock);
        var state = new EntitlementState(false, new(Start, End), 17);
        var first = policy.Evaluate(state, Start);
        var second = policy.Evaluate(state, Start.ToOffset(TimeSpan.FromHours(2)));
        Assert.Equal(first, second);
        Assert.True(first.CanAccessWeb);
        Assert.Equal(17, first.CloudStorageQuota);
        Assert.Equal(0, clock.Reads);
    }

    [Fact]
    public void ExplicitInstantAlsoRejectsNullState()
    {
        Assert.Throws<ArgumentNullException>(() => new EntitlementPolicy(new ManualClock()).Evaluate(null!, Start));
    }

    private static EntitlementDecision Evaluate(EntitlementState state, DateTimeOffset now) =>
        new EntitlementPolicy(new ManualClock { UtcNow = now }).Evaluate(state);

    private sealed class ManualClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; }
    }

    private sealed class CountingClock(DateTimeOffset now) : IClock
    {
        public int Reads { get; private set; }
        public DateTimeOffset UtcNow { get { Reads++; return now; } }
    }
}
