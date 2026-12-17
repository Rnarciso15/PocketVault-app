// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Http;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

/// <summary>ADR-0062 (adenda 2026-11-17): ativação online obrigatória, uso offline depois de ativada. Só dados sintéticos.</summary>
public sealed class DesktopActivationServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-17T10:00:00Z");

    [Fact]
    public async Task A_fresh_installation_is_not_activated_and_needs_no_network_to_find_out()
    {
        var rig = new Rig();

        Assert.False(await rig.Service.IsActivatedAsync(CancellationToken.None));
        Assert.Equal(0, rig.Gateway.ProfileCalls);
    }

    [Fact]
    public async Task Successful_account_authorization_activates_and_stores_only_non_secret_identifiers()
    {
        var rig = new Rig();

        var attempt = await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);

        Assert.Equal(DesktopActivationAttempt.Activated, attempt);
        Assert.True(await rig.Service.IsActivatedAsync(CancellationToken.None));
        var record = Assert.IsType<DesktopActivationRecord>(rig.Activation.Record);
        Assert.Equal(rig.Gateway.AccountId, record.AccountId);
        Assert.Equal(rig.Credentials.DeviceId, record.DeviceId);
        Assert.Equal(Now, record.ActivatedUtc);
        Assert.Equal(Now, record.LastValidatedUtc);
        Assert.DoesNotContain(typeof(DesktopActivationRecord).GetProperties(),
            property => property.Name.Contains("Token", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Without_network_the_first_activation_does_not_succeed()
    {
        var rig = new Rig { Gateway = { LinkUnavailable = true } };

        var attempt = await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);

        Assert.Equal(DesktopActivationAttempt.NoNetwork, attempt);
        Assert.False(await rig.Service.IsActivatedAsync(CancellationToken.None));
        Assert.Null(rig.Activation.Record);
    }

    [Fact]
    public async Task A_credential_that_cannot_be_confirmed_by_the_server_does_not_activate()
    {
        var rig = new Rig { Gateway = { ProfileUnavailable = true } };

        var attempt = await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);

        Assert.Equal(DesktopActivationAttempt.NoNetwork, attempt);
        Assert.Null(rig.Activation.Record);
    }

    [Fact]
    public async Task Declining_the_browser_consent_does_not_activate()
    {
        var rig = new Rig { Gateway = { LinkCancelled = true } };

        var attempt = await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);

        Assert.Equal(DesktopActivationAttempt.Cancelled, attempt);
        Assert.Null(rig.Activation.Record);
    }

    [Fact]
    public async Task A_missing_or_non_https_server_blocks_activation_before_any_browser_is_opened()
    {
        var rig = new Rig("http://localhost:5000/");

        var attempt = await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);

        Assert.Equal(DesktopActivationAttempt.ServerNotConfigured, attempt);
        Assert.Equal(0, rig.Gateway.LinkCalls);
    }

    [Fact]
    public async Task An_activated_installation_keeps_working_when_the_server_is_unreachable()
    {
        var rig = new Rig();
        await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);
        rig.Gateway.ProfileUnavailable = true;
        rig.Clock.Advance(TimeSpan.FromDays(10));

        var outcome = await rig.Service.RevalidateAsync(force: false, CancellationToken.None);

        Assert.Equal(DesktopRevalidationOutcome.Unreachable, outcome);
        Assert.True(await rig.Service.IsActivatedAsync(CancellationToken.None));
    }

    [Fact]
    public async Task An_expired_account_credential_suggests_renewal_but_never_blocks_offline_use()
    {
        var rig = new Rig();
        await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);
        rig.Clock.Advance(TimeSpan.FromDays(60));

        var outcome = await rig.Service.RevalidateAsync(force: false, CancellationToken.None);

        Assert.Equal(DesktopRevalidationOutcome.RenewalSuggested, outcome);
        Assert.True(await rig.Service.IsActivatedAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_server_rejection_clears_the_activation_so_the_user_must_activate_again()
    {
        var rig = new Rig();
        await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);
        rig.Gateway.ProfileRejected = true;
        rig.Clock.Advance(TimeSpan.FromDays(2));

        var outcome = await rig.Service.RevalidateAsync(force: false, CancellationToken.None);

        Assert.Equal(DesktopRevalidationOutcome.Revoked, outcome);
        Assert.False(await rig.Service.IsActivatedAsync(CancellationToken.None));
        Assert.Null(rig.Activation.Record);
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.Unauthorized, true)]
    [InlineData(System.Net.HttpStatusCode.Forbidden, false)]
    [InlineData(System.Net.HttpStatusCode.BadRequest, false)]
    [InlineData(System.Net.HttpStatusCode.TooManyRequests, false)]
    [InlineData(System.Net.HttpStatusCode.InternalServerError, false)]
    public async Task Only_an_explicit_401_revokes_through_the_real_gateway_other_refusals_stay_offline(System.Net.HttpStatusCode status, bool revokes)
    {
        var activation = new ActivationStore { Record = new DesktopActivationRecord(Guid.NewGuid(), Guid.NewGuid(), Now, Now) };
        var credentials = new Credentials { DeviceId = Guid.NewGuid() };
        credentials.Credential = new DesktopAccountCredential(credentials.DeviceId, new string('B', 43), Now.AddDays(30));
        var clock = new Clock(Now);
        using var gateway = new DesktopAccountGateway(new Endpoints(new DesktopServerEndpoint(new Uri("https://cloud.example.test/"))),
            new StatusHandler(status), _ => { }, TimeSpan.FromSeconds(1));
        using var account = new DesktopAccountService(new Endpoints(new DesktopServerEndpoint(new Uri("https://cloud.example.test/"))), credentials, gateway, clock);
        var service = new DesktopActivationService(account, activation, clock);
        clock.Advance(TimeSpan.FromDays(2));

        var outcome = await service.RevalidateAsync(force: false, CancellationToken.None);

        if (revokes)
        {
            Assert.Equal(DesktopRevalidationOutcome.Revoked, outcome);
            Assert.Null(activation.Record);
        }
        else
        {
            Assert.NotEqual(DesktopRevalidationOutcome.Revoked, outcome);
            Assert.NotNull(activation.Record);
            Assert.NotNull(credentials.Credential);
            Assert.True(await service.IsActivatedAsync(CancellationToken.None));
        }
    }

    private sealed class StatusHandler(System.Net.HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("<html>synthetic</html>") });
    }

    [Fact]
    public async Task A_profile_from_another_account_is_treated_as_revoked()
    {
        var rig = new Rig();
        await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);
        rig.Gateway.AccountId = Guid.NewGuid();
        rig.Clock.Advance(TimeSpan.FromDays(2));

        var outcome = await rig.Service.RevalidateAsync(force: false, CancellationToken.None);

        Assert.Equal(DesktopRevalidationOutcome.Revoked, outcome);
        Assert.Null(rig.Activation.Record);
    }

    [Fact]
    public async Task A_successful_revalidation_refreshes_the_timestamp_and_is_skipped_until_due()
    {
        var rig = new Rig();
        await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None);
        var calls = rig.Gateway.ProfileCalls;
        rig.Clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(DesktopRevalidationOutcome.NotDue, await rig.Service.RevalidateAsync(force: false, CancellationToken.None));
        Assert.Equal(calls, rig.Gateway.ProfileCalls);

        rig.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(DesktopRevalidationOutcome.Valid, await rig.Service.RevalidateAsync(force: false, CancellationToken.None));
        Assert.Equal(rig.Clock.GetUtcNow(), rig.Activation.Record!.LastValidatedUtc);
        Assert.Equal(Now, rig.Activation.Record.ActivatedUtc);
    }

    [Fact]
    public async Task Revalidation_without_an_activation_reports_not_activated_and_never_calls_the_server()
    {
        var rig = new Rig();

        Assert.Equal(DesktopRevalidationOutcome.NotActivated, await rig.Service.RevalidateAsync(force: true, CancellationToken.None));
        Assert.Equal(0, rig.Gateway.ProfileCalls);
    }

    [Fact]
    public async Task An_already_linked_online_account_is_adopted_without_a_second_login()
    {
        var rig = new Rig();
        rig.Credentials.DeviceId = Guid.NewGuid();
        rig.Credentials.Credential = new(rig.Credentials.DeviceId, new string('A', 43), Now.AddDays(10));

        Assert.True(await rig.Service.IsActivatedAsync(CancellationToken.None));
        Assert.Equal(rig.Gateway.AccountId, rig.Activation.Record!.AccountId);
        Assert.Equal(0, rig.Gateway.LinkCalls);
    }

    [Fact]
    public async Task An_already_linked_account_that_is_offline_is_not_adopted()
    {
        var rig = new Rig { Gateway = { ProfileUnavailable = true } };
        rig.Credentials.DeviceId = Guid.NewGuid();
        rig.Credentials.Credential = new(rig.Credentials.DeviceId, new string('A', 43), Now.AddDays(10));

        Assert.False(await rig.Service.IsActivatedAsync(CancellationToken.None));
    }

    private sealed class Rig : IDisposable
    {
        public Rig(string endpoint = "https://cloud.example.test/")
        {
            Account = new DesktopAccountService(new Endpoints(new DesktopServerEndpoint(new Uri(endpoint))), Credentials, Gateway, Clock);
            Service = new DesktopActivationService(Account, Activation, Clock);
        }

        public Clock Clock { get; } = new(Now);
        public Credentials Credentials { get; } = new();
        public Gateway Gateway { get; } = new();
        public ActivationStore Activation { get; } = new();
        public DesktopAccountService Account { get; }
        public DesktopActivationService Service { get; }
        public void Dispose() => Account.Dispose();
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public void Advance(TimeSpan span) => _now += span;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class ActivationStore : IDesktopActivationStore
    {
        public DesktopActivationRecord? Record { get; set; }
        public Task<DesktopActivationRecord?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Record);
        public Task SaveAsync(DesktopActivationRecord record, CancellationToken cancellationToken) { Record = record; return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken) { Record = null; return Task.CompletedTask; }
    }

    private sealed class Endpoints(DesktopServerEndpoint endpoint) : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult<DesktopServerEndpoint?>(endpoint);
        public Task SaveAsync(DesktopServerEndpoint value, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Credentials : IDesktopAccountCredentialStore
    {
        public Guid DeviceId { get; set; }
        public DesktopAccountCredential? Credential { get; set; }
        public Task<Guid> GetOrCreateDeviceIdAsync(CancellationToken cancellationToken)
        {
            if (DeviceId == Guid.Empty) DeviceId = Guid.NewGuid();
            return Task.FromResult(DeviceId);
        }
        public Task<DesktopAccountCredential?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Credential);
        public Task SaveAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) { Credential = credential; DeviceId = credential.DeviceId; return Task.CompletedTask; }
        public Task ClearCredentialAsync(CancellationToken cancellationToken) { Credential = null; return Task.CompletedTask; }
    }

    private sealed class Gateway : IDesktopAccountGateway
    {
        public Guid AccountId { get; set; } = Guid.NewGuid();
        public int LinkCalls { get; private set; }
        public int ProfileCalls { get; private set; }
        public bool LinkUnavailable { get; set; }
        public bool LinkCancelled { get; set; }
        public bool ProfileUnavailable { get; set; }
        public bool ProfileRejected { get; set; }

        public Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken)
        {
            LinkCalls++;
            if (LinkUnavailable) return Task.FromException<DesktopAccountCredential>(new AccountGatewayUnavailableException());
            if (LinkCancelled) return Task.FromException<DesktopAccountCredential>(new AccountAuthorizationCancelledException());
            return Task.FromResult(new DesktopAccountCredential(deviceId, new string('B', 43), Now.AddDays(30)));
        }

        public Task<DesktopAccountProfile> GetProfileAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
        {
            ProfileCalls++;
            if (ProfileRejected) return Task.FromException<DesktopAccountProfile>(new AccountCredentialRejectedException());
            if (ProfileUnavailable) return Task.FromException<DesktopAccountProfile>(new AccountGatewayUnavailableException());
            return Task.FromResult(new DesktopAccountProfile(AccountId, credential.DeviceId, null, "synthetic@example.invalid", true,
                "Synthetic device", Now, credential.ExpiresUtc));
        }

        public Task<DesktopFamilySnapshot> GetFamilyAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) =>
            Task.FromResult(new DesktopFamilySnapshot("none", null, null, null, [], []));
        public Task RevokeAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
