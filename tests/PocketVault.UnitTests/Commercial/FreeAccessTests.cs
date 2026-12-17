// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Core.Security;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Quotas;

namespace PocketVault.UnitTests.Commercial;

/// <summary>Modelo gratuito (2026-12-02): sem subscrição nem licença, apenas quotas técnicas. Contas sintéticas.</summary>
public sealed class FreeAccessTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static CloudEntitlementService Service(CloudTechnicalQuotas? quotas = null)
    {
        var clock = new FixedClock(Now);
        return new CloudEntitlementService(new FreeCloudEntitlementSource(quotas ?? new CloudTechnicalQuotas()), new EntitlementPolicy(clock), clock);
    }

    [Fact]
    public async Task Any_authenticated_account_is_active_with_the_technical_storage_quota_and_no_subscription()
    {
        var result = await Service().EvaluateAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsActive);
        Assert.Equal(50_000_000, result.QuotaBytes);
    }

    [Fact]
    public async Task Quota_comes_from_configuration_not_from_a_plan()
    {
        var result = await Service(new CloudTechnicalQuotas { StorageBytesPerAccount = 120_000_000 }).EvaluateAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(120_000_000, result.QuotaBytes);
    }

    [Fact]
    public async Task Unknown_account_is_not_granted_access()
    {
        var result = await Service().EvaluateAsync(Guid.Empty, CancellationToken.None);

        Assert.False(result.IsActive);
        Assert.False(result.Allows(CloudCredentialKind.WebCookie, CloudRequestOperation.Read));
    }

    [Theory]
    [InlineData(CloudCredentialKind.WebCookie, CloudRequestOperation.Read, true)]
    [InlineData(CloudCredentialKind.WebCookie, CloudRequestOperation.Write, true)]
    [InlineData(CloudCredentialKind.DesktopBearer, CloudRequestOperation.Sync, true)]
    // Os limites de credencial (extensão só lê; escritor de entradas só escreve) não são direitos comerciais e mantêm-se.
    [InlineData(CloudCredentialKind.ExtensionBearer, CloudRequestOperation.Read, true)]
    [InlineData(CloudCredentialKind.ExtensionBearer, CloudRequestOperation.Write, false)]
    [InlineData(CloudCredentialKind.ExtensionEntryWriter, CloudRequestOperation.Write, true)]
    [InlineData(CloudCredentialKind.ExtensionEntryWriter, CloudRequestOperation.Read, false)]
    public async Task Credential_scoping_is_preserved_under_free_access(CloudCredentialKind credential, CloudRequestOperation operation, bool allowed)
    {
        var result = await Service().EvaluateAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(allowed, result.Allows(credential, operation));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999_999)]
    [InlineData(100_000_000_001)]
    public void Storage_quota_outside_the_safe_bounds_is_rejected(long bytes)
    {
        Assert.Throws<InvalidOperationException>(() => new CloudTechnicalQuotas { StorageBytesPerAccount = bytes }.Validate());
    }

    [Fact]
    public void Default_quotas_are_the_documented_working_hypotheses_and_valid()
    {
        var q = new CloudTechnicalQuotas().Validate();

        Assert.Equal(10_000, q.MaxCredentialsPerAccount);
        Assert.Equal(20, q.MaxRegisteredDevices);
        Assert.Equal(10, q.MaxConcurrentSessions);
        Assert.Equal(60, q.SyncRequestsPerMinutePerAccount);
        Assert.Equal(5, q.FailedAuthenticationAttempts);
        Assert.Equal(15, q.FailedAuthenticationWindowMinutes);
        Assert.Equal(5, q.CloudBackupVersions);
        Assert.Equal(30, q.CloudBackupRetentionDays);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
