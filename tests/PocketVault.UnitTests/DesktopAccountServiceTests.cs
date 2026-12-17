// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

public sealed class DesktopAccountServiceTests
{
    [Fact]
    public async Task Expired_account_credential_is_cleared_without_changing_stable_device_identity()
    {
        var store = new CredentialStore();
        var deviceId = Guid.NewGuid();
        store.DeviceId = deviceId;
        store.Credential = new DesktopAccountCredential(deviceId, "synthetic-token", DateTimeOffset.Parse("2026-11-01T00:00:00Z"));
        using var service = CreateService(store, new FakeGateway(), "https://cloud.example.test/", DateTimeOffset.Parse("2026-11-03T00:00:00Z"));

        var status = await service.LoadAsync(CancellationToken.None);

        Assert.Equal(DesktopAccountState.Expired, status.State);
        Assert.Equal(deviceId, status.DeviceId);
        Assert.Null(store.Credential);
        Assert.Equal(deviceId, await store.GetOrCreateDeviceIdAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Offline_account_retains_credential_and_reports_device_identity()
    {
        var store = new CredentialStore();
        var deviceId = Guid.NewGuid();
        store.DeviceId = deviceId;
        store.Credential = new DesktopAccountCredential(deviceId, "synthetic-token", DateTimeOffset.Parse("2026-12-01T00:00:00Z"));
        var gateway = new FakeGateway { ProfileUnavailable = true };
        using var service = CreateService(store, gateway, "https://cloud.example.test/", DateTimeOffset.Parse("2026-11-03T00:00:00Z"));

        var status = await service.LoadAsync(CancellationToken.None);

        Assert.Equal(DesktopAccountState.Offline, status.State);
        Assert.Equal(deviceId, status.DeviceId);
        Assert.NotNull(store.Credential);
    }

    [Fact]
    public async Task Non_https_endpoint_cannot_start_account_authorization()
    {
        var store = new CredentialStore();
        var gateway = new FakeGateway();
        using var service = CreateService(store, gateway, "http://localhost:5000/", DateTimeOffset.UtcNow);

        var status = await service.LinkAsync("Synthetic device", CancellationToken.None);

        Assert.Equal(DesktopAccountState.Error, status.State);
        Assert.Equal(0, gateway.LinkCalls);
        Assert.Null(store.Credential);
    }

    [Fact]
    public async Task Reading_family_without_a_linked_account_reports_not_linked()
    {
        var store = new CredentialStore();
        var gateway = new FakeGateway();
        using var service = CreateService(store, gateway, "https://cloud.example.test/", DateTimeOffset.Parse("2026-11-03T00:00:00Z"));

        var result = await service.ReadFamilyAsync(CancellationToken.None);

        Assert.Equal(DesktopAccountState.NotLinked, result.State);
        Assert.Null(result.Family);
        Assert.Equal(0, gateway.FamilyCalls);
    }

    [Fact]
    public async Task Reading_family_returns_the_server_projection_for_a_linked_account()
    {
        var store = new CredentialStore();
        var deviceId = Guid.NewGuid();
        store.Credential = new DesktopAccountCredential(deviceId, "synthetic-token", DateTimeOffset.Parse("2026-12-01T00:00:00Z"));
        var family = new DesktopFamilySnapshot("holder", Guid.NewGuid(), 5, 150_000_000,
            [new DesktopFamilyMember(Guid.NewGuid(), "holder"), new DesktopFamilyMember(Guid.NewGuid(), "member")], []);
        var gateway = new FakeGateway { Family = family };
        using var service = CreateService(store, gateway, "https://cloud.example.test/", DateTimeOffset.Parse("2026-11-03T00:00:00Z"));

        var result = await service.ReadFamilyAsync(CancellationToken.None);

        Assert.Equal(DesktopAccountState.Online, result.State);
        Assert.Same(family, result.Family);
        Assert.Equal(deviceId, result.DeviceId);
        Assert.Equal(1, gateway.FamilyCalls);
    }

    [Fact]
    public async Task Offline_family_read_retains_the_account_credential()
    {
        var store = new CredentialStore();
        var deviceId = Guid.NewGuid();
        store.Credential = new DesktopAccountCredential(deviceId, "synthetic-token", DateTimeOffset.Parse("2026-12-01T00:00:00Z"));
        var gateway = new FakeGateway { FamilyUnavailable = true };
        using var service = CreateService(store, gateway, "https://cloud.example.test/", DateTimeOffset.Parse("2026-11-03T00:00:00Z"));

        var result = await service.ReadFamilyAsync(CancellationToken.None);

        Assert.Equal(DesktopAccountState.Offline, result.State);
        Assert.Equal(deviceId, result.DeviceId);
        Assert.NotNull(store.Credential);
    }

    private static DesktopAccountService CreateService(CredentialStore credentials, FakeGateway gateway,
        string endpoint, DateTimeOffset now) => new(new EndpointStore(new DesktopServerEndpoint(new Uri(endpoint))),
        credentials, gateway, new TestTimeProvider(now));

    private sealed class CredentialStore : IDesktopAccountCredentialStore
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

    private sealed class EndpointStore(DesktopServerEndpoint endpoint) : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult<DesktopServerEndpoint?>(endpoint);
        public Task SaveAsync(DesktopServerEndpoint value, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeGateway : IDesktopAccountGateway
    {
        public int LinkCalls { get; private set; }
        public int FamilyCalls { get; private set; }
        public bool ProfileUnavailable { get; init; }
        public bool FamilyUnavailable { get; init; }
        public bool FamilyRejected { get; init; }
        public DesktopFamilySnapshot? Family { get; init; } = new("none", null, null, null, [], []);
        public Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken)
        {
            LinkCalls++;
            return Task.FromResult(new DesktopAccountCredential(deviceId, "synthetic-token", DateTimeOffset.UtcNow.AddDays(30)));
        }
        public Task<DesktopAccountProfile> GetProfileAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) =>
            ProfileUnavailable ? Task.FromException<DesktopAccountProfile>(new AccountGatewayUnavailableException())
            : Task.FromResult(new DesktopAccountProfile(Guid.NewGuid(), credential.DeviceId, null, "SYNTHETIC@EXAMPLE.INVALID", false,
                "Synthetic device", DateTimeOffset.UtcNow, credential.ExpiresUtc));
        public Task<DesktopFamilySnapshot> GetFamilyAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
        {
            FamilyCalls++;
            if (FamilyRejected) return Task.FromException<DesktopFamilySnapshot>(new AccountCredentialRejectedException());
            if (FamilyUnavailable) return Task.FromException<DesktopFamilySnapshot>(new AccountGatewayUnavailableException());
            return Task.FromResult(Family!);
        }
        public Task RevokeAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
