// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Core.Security;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.UnitTests.Licensing;

public sealed class CloudEntitlementServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddDays(31);
    private static readonly Guid AccountId = Guid.Parse("31eac811-9d9d-4f61-990b-847ebec25200");

    [Fact]
    public async Task Missing_entitlement_fails_closed()
    {
        var service = Create(null, Start);

        var result = await service.EvaluateAsync(AccountId, CancellationToken.None);

        Assert.Equal(CloudEntitlementStatus.Unknown, result.Status);
        Assert.Equal(0, result.QuotaBytes);
    }

    [Fact]
    public async Task Active_entitlement_provides_access_and_quota()
    {
        var service = Create(new(false, new(Start, End), 5_000_000_000), Start);

        var result = await service.EvaluateAsync(AccountId, CancellationToken.None);

        Assert.Equal(CloudEntitlementStatus.Active, result.Status);
        Assert.Equal(5_000_000_000, result.QuotaBytes);
    }

    [Fact]
    public async Task Period_end_is_exclusive_and_denies_cloud_access()
    {
        var service = Create(new(false, new(Start, End), 5_000_000_000), End);

        var result = await service.EvaluateAsync(AccountId, CancellationToken.None);

        Assert.Equal(CloudEntitlementStatus.Expired, result.Status);
        Assert.Equal(0, result.QuotaBytes);
    }

    [Fact]
    public async Task Expired_entitlement_remains_denied_after_thirty_days()
    {
        var service = Create(new(false, new(Start, End), 5_000_000_000), End.AddDays(30));

        var result = await service.EvaluateAsync(AccountId, CancellationToken.None);

        Assert.Equal(CloudEntitlementStatus.Expired, result.Status);
    }

    [Fact]
    public async Task Source_failure_fails_closed_without_returning_exception_details()
    {
        var source = new MutableSource { Failure = new InvalidOperationException("synthetic-source-secret") };
        var clock = new ManualClock(Start);
        var service = new CloudEntitlementService(source, new EntitlementPolicy(clock), clock);

        var result = await service.EvaluateAsync(AccountId, CancellationToken.None);

        Assert.Equal(CloudEntitlementStatus.Unavailable, result.Status);
        Assert.DoesNotContain("synthetic-source-secret", result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revocation_is_observed_on_the_next_evaluation()
    {
        var source = new MutableSource { State = new(false, new(Start, End), 5_000_000_000) };
        var clock = new ManualClock(Start);
        var service = new CloudEntitlementService(source, new EntitlementPolicy(clock), clock);

        Assert.Equal(CloudEntitlementStatus.Active, (await service.EvaluateAsync(AccountId, CancellationToken.None)).Status);
        source.State = null;
        Assert.Equal(CloudEntitlementStatus.Unknown, (await service.EvaluateAsync(AccountId, CancellationToken.None)).Status);
    }

    [Fact]
    public void Expired_access_excludes_every_cloud_credential_and_operation()
    {
        var recovery = new CloudEntitlementEvaluation(CloudEntitlementStatus.Expired, 0, End);

        foreach (var credential in Enum.GetValues<CloudCredentialKind>())
        foreach (var operation in Enum.GetValues<CloudRequestOperation>())
            Assert.False(recovery.Allows(credential, operation));
    }

    [Fact]
    public void Active_access_is_rechecked_by_membership_and_authentication_boundaries()
    {
        var active = new CloudEntitlementEvaluation(CloudEntitlementStatus.Active, 5_000_000_000, Start);

        Assert.True(active.Allows(CloudCredentialKind.WebCookie, CloudRequestOperation.Read));
        Assert.True(active.Allows(CloudCredentialKind.WebCookie, CloudRequestOperation.Write));
        Assert.True(active.Allows(CloudCredentialKind.DesktopBearer, CloudRequestOperation.Sync));
        Assert.True(active.Allows(CloudCredentialKind.ExtensionBearer, CloudRequestOperation.Read));
        Assert.False(active.Allows(CloudCredentialKind.ExtensionBearer, CloudRequestOperation.Write));
        Assert.False(active.Allows(CloudCredentialKind.ExtensionBearer, CloudRequestOperation.Sync));
    }

    private static CloudEntitlementService Create(EntitlementState? state, DateTimeOffset now)
    {
        var clock = new ManualClock(now);
        return new CloudEntitlementService(new MutableSource { State = state }, new EntitlementPolicy(clock), clock);
    }

    private sealed class MutableSource : ICloudEntitlementSource
    {
        public EntitlementState? State { get; set; }
        public Exception? Failure { get; set; }

        public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
        {
            if (Failure is not null) throw Failure;
            return Task.FromResult<CloudEntitlementSnapshot?>(State is null ? null : new(CloudEntitlementStatus.Active, State));
        }
    }

    private sealed class ManualClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; } = now;
    }
}
