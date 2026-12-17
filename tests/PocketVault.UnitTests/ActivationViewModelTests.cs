// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>Ecrã de ativação (ADR-0062, adenda de 2026-11-17). Dados sintéticos; nenhum browser nem rede reais.</summary>
public sealed class ActivationViewModelTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-17T10:00:00Z");

    [Fact]
    public async Task An_activated_installation_opens_without_showing_the_gate_or_touching_the_network()
    {
        var rig = new Rig();
        rig.Activation.Record = new(Guid.NewGuid(), Guid.NewGuid(), Now, Now);
        var raised = 0;
        rig.Model.Activated += (_, _) => raised++;

        await rig.Model.InitializeAsync();

        Assert.Equal(1, raised);
        Assert.Equal(ActivationViewState.Activated, rig.Model.State);
        Assert.Equal(0, rig.Gateway.LinkCalls);
        Assert.Equal(0, rig.Gateway.ProfileCalls);
    }

    [Fact]
    public async Task A_fresh_installation_explains_that_the_account_is_required_even_for_the_free_plan()
    {
        var rig = new Rig();

        await rig.Model.InitializeAsync();

        Assert.Equal(ActivationViewState.Required, rig.Model.State);
        Assert.True(rig.Model.CanActivate);
        Assert.Equal("Iniciar sessão ou criar conta", rig.Model.ActivateLabel);
    }

    [Fact]
    public async Task Without_network_the_first_activation_blocks_and_never_opens_the_browser()
    {
        var rig = new Rig(networkAvailable: false);
        var raised = 0;
        rig.Model.Activated += (_, _) => raised++;
        await rig.Model.InitializeAsync();

        await rig.Model.ActivateCommand.ExecuteAsync(null);

        Assert.Equal(ActivationViewState.NoNetwork, rig.Model.State);
        Assert.Equal(0, rig.Gateway.LinkCalls);
        Assert.Equal(0, raised);
        Assert.Contains("precisa de Internet", rig.Model.Message);
        Assert.Equal("Tentar outra vez", rig.Model.ActivateLabel);
    }

    [Fact]
    public async Task Waiting_for_the_browser_mentions_the_mfa_step_and_success_opens_the_vault()
    {
        var rig = new Rig { Gateway = { Hold = new TaskCompletionSource() } };
        var raised = 0;
        rig.Model.Activated += (_, _) => raised++;
        await rig.Model.InitializeAsync();

        var running = rig.Model.ActivateCommand.ExecuteAsync(null);
        await rig.Gateway.Started.Task;

        Assert.Equal(ActivationViewState.WaitingForBrowser, rig.Model.State);
        Assert.Contains("Conclui a autenticação no navegador", rig.Model.Message);
        Assert.False(rig.Model.ShowActivate);
        Assert.False(rig.Model.CanActivate);
        rig.Gateway.Hold!.SetResult();
        await running;

        Assert.Equal(ActivationViewState.Activated, rig.Model.State);
        Assert.Equal(1, raised);
        Assert.NotNull(rig.Activation.Record);
    }

    [Fact]
    public async Task Cancelling_while_waiting_returns_to_the_start_without_activating()
    {
        var rig = new Rig { Gateway = { Hold = new TaskCompletionSource() } };
        var raised = 0;
        rig.Model.Activated += (_, _) => raised++;
        await rig.Model.InitializeAsync();
        var running = rig.Model.ActivateCommand.ExecuteAsync(null);
        await rig.Gateway.Started.Task;

        rig.Model.CancelCommand.Execute(null);
        await running;

        Assert.Equal(ActivationViewState.Required, rig.Model.State);
        Assert.Contains("cancelada", rig.Model.Message);
        Assert.Equal(0, raised);
        Assert.Null(rig.Activation.Record);
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_reports_no_network_and_a_retry_can_succeed()
    {
        var rig = new Rig { Gateway = { LinkUnavailable = true } };
        await rig.Model.InitializeAsync();

        await rig.Model.ActivateCommand.ExecuteAsync(null);
        Assert.Equal(ActivationViewState.Failed, rig.Model.State);

        rig.Gateway.LinkUnavailable = false;
        await rig.Model.ActivateCommand.ExecuteAsync(null);

        Assert.Equal(ActivationViewState.Activated, rig.Model.State);
    }

    [Fact]
    public async Task Refusing_the_consent_in_the_browser_keeps_the_gate_closed_with_a_clear_message()
    {
        var rig = new Rig { Gateway = { LinkCancelled = true } };
        await rig.Model.InitializeAsync();

        await rig.Model.ActivateCommand.ExecuteAsync(null);

        Assert.Equal(ActivationViewState.Required, rig.Model.State);
        Assert.Contains("Recusaste", rig.Model.Message);
        Assert.Null(rig.Activation.Record);
    }

    [Fact]
    public async Task A_missing_endpoint_cannot_activate_or_open_the_browser()
    {
        var rig = new Rig(endpoint: null);
        await rig.Model.InitializeAsync();
        await rig.Model.ActivateCommand.ExecuteAsync(null);

        Assert.Equal(ActivationViewState.Failed, rig.Model.State);
        Assert.Null(rig.Endpoints.Saved);
        Assert.Equal(0, rig.Gateway.LinkCalls);
    }

    [Fact]
    public async Task Exit_is_the_only_way_out_without_activation_and_raises_the_exit_request()
    {
        var rig = new Rig();
        var exits = 0;
        rig.Model.ExitRequested += (_, _) => exits++;
        await rig.Model.InitializeAsync();

        rig.Model.ExitCommand.Execute(null);

        Assert.Equal(1, exits);
        Assert.Equal(ActivationViewState.Required, rig.Model.State);
    }

    private sealed class Rig
    {
        public Rig(bool networkAvailable = true, string? endpoint = "https://cloud.example.test/")
        {
            Endpoints = new Endpoints(endpoint is null ? null : new DesktopServerEndpoint(new Uri(endpoint)));
            var account = new DesktopAccountService(Endpoints, Credentials, Gateway, new Clock(Now));
            Model = new ActivationViewModel(new DesktopActivationService(account, Activation, new Clock(Now)),
                () => networkAvailable, "Synthetic device");
        }

        public Endpoints Endpoints { get; }
        public Credentials Credentials { get; } = new();
        public Gateway Gateway { get; } = new();
        public Activation Activation { get; } = new();
        public ActivationViewModel Model { get; }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Activation : IDesktopActivationStore
    {
        public DesktopActivationRecord? Record { get; set; }
        public Task<DesktopActivationRecord?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Record);
        public Task SaveAsync(DesktopActivationRecord record, CancellationToken cancellationToken) { Record = record; return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken) { Record = null; return Task.CompletedTask; }
    }

    private sealed class Endpoints(DesktopServerEndpoint? initial) : IDesktopServerEndpointStore
    {
        private DesktopServerEndpoint? _current = initial;
        public DesktopServerEndpoint? Saved { get; private set; }
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_current);
        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default)
        {
            if (endpoint.Address.Scheme != Uri.UriSchemeHttps) throw new ArgumentException("invalid");
            _current = Saved = endpoint;
            return Task.CompletedTask;
        }
    }

    private sealed class Credentials : IDesktopAccountCredentialStore
    {
        private Guid _deviceId;
        private DesktopAccountCredential? _credential;
        public Task<Guid> GetOrCreateDeviceIdAsync(CancellationToken cancellationToken)
        {
            if (_deviceId == Guid.Empty) _deviceId = Guid.NewGuid();
            return Task.FromResult(_deviceId);
        }
        public Task<DesktopAccountCredential?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(_credential);
        public Task SaveAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) { _credential = credential; _deviceId = credential.DeviceId; return Task.CompletedTask; }
        public Task ClearCredentialAsync(CancellationToken cancellationToken) { _credential = null; return Task.CompletedTask; }
    }

    private sealed class Gateway : IDesktopAccountGateway
    {
        public int LinkCalls { get; private set; }
        public int ProfileCalls { get; private set; }
        public bool LinkUnavailable { get; set; }
        public bool LinkCancelled { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken)
        {
            LinkCalls++;
            Started.TrySetResult();
            if (Hold is not null) await Hold.Task.WaitAsync(cancellationToken);
            if (LinkUnavailable) throw new AccountGatewayUnavailableException();
            if (LinkCancelled) throw new AccountAuthorizationCancelledException();
            return new DesktopAccountCredential(deviceId, new string('C', 43), Now.AddDays(30));
        }

        public Task<DesktopAccountProfile> GetProfileAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
        {
            ProfileCalls++;
            return Task.FromResult(new DesktopAccountProfile(Guid.NewGuid(), credential.DeviceId, null, "synthetic@example.invalid",
                true, "Synthetic device", Now, credential.ExpiresUtc));
        }

        public Task<DesktopFamilySnapshot> GetFamilyAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) =>
            Task.FromResult(new DesktopFamilySnapshot("none", null, null, null, [], []));
        public Task RevokeAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
