// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// Renovação da ligação à conta e revogação explícita (ADR-0062, adendas de 2026-11-17 e 2026-11-18). Relógio injetável,
/// sem browser nem rede reais, só dados sintéticos.
/// </summary>
public sealed class ConnectionRenewalTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");

    [Fact]
    public void The_warning_window_is_a_named_constant_of_seven_days()
    {
        Assert.Equal(TimeSpan.FromDays(7), DesktopActivationService.RenewalWarningWindow);
    }

    [Fact]
    public async Task A_fresh_connection_shows_no_banner()
    {
        var rig = await Rig.ActivatedAsync();

        await rig.Model.RefreshAsync();

        Assert.False(rig.Model.IsVisible);
        Assert.Equal(DesktopConnectionRenewalKind.None, (await rig.Service.GetRenewalStatusAsync(CancellationToken.None)).Kind);
    }

    [Fact]
    public async Task The_banner_appears_inside_the_warning_window_with_the_days_left_in_informal_portuguese()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(23) + TimeSpan.FromHours(1)); // faltam 6 dias e 23 h: 7 dias

        await rig.Model.RefreshAsync();

        Assert.True(rig.Model.IsVisible);
        Assert.False(rig.Model.IsExpired);
        Assert.Equal("A ligação à tua conta expira dentro de 7 dias.", rig.Model.Title);
        Assert.Contains("continua a funcionar, mesmo sem Internet", rig.Model.Message);
        Assert.Contains("código MFA", rig.Model.Message);
        Assert.Equal("Renovar agora", rig.Model.ActionLabel);
        Assert.True(rig.Model.RenewCommand.CanExecute(null));
    }

    [Fact]
    public async Task Outside_the_window_by_a_little_there_is_still_no_banner()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(22) + TimeSpan.FromHours(23)); // faltam 7 dias e 1 h

        await rig.Model.RefreshAsync();

        Assert.False(rig.Model.IsVisible);
    }

    [Fact]
    public async Task The_last_day_says_it_expires_within_24_hours()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(29) + TimeSpan.FromHours(6));

        await rig.Model.RefreshAsync();

        Assert.Equal("A ligação à tua conta expira nas próximas 24 horas.", rig.Model.Title);
    }

    [Fact]
    public async Task An_expired_connection_has_its_own_clear_state_and_offline_use_continues()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(40));
        rig.Gateway.ProfileUnavailable = true;

        var outcome = await rig.Service.RevalidateAsync(force: true, CancellationToken.None);
        await rig.Model.RefreshAsync();

        Assert.Equal(DesktopRevalidationOutcome.RenewalSuggested, outcome);
        Assert.True(rig.Model.IsVisible);
        Assert.True(rig.Model.IsExpired);
        Assert.Equal("A ligação à tua conta expirou.", rig.Model.Title);
        Assert.Contains("Continuas a abrir e a usar o cofre, mesmo sem Internet", rig.Model.Message);
        Assert.True(await rig.Service.IsActivatedAsync(CancellationToken.None));
        Assert.NotNull(rig.Activation.Record);
    }

    [Fact]
    public async Task Without_an_activation_the_banner_stays_hidden()
    {
        var rig = new Rig();

        await rig.Model.RefreshAsync();

        Assert.False(rig.Model.IsVisible);
    }

    [Fact]
    public async Task Renewing_reuses_the_link_flow_extends_the_connection_and_hides_the_banner()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(25));
        await rig.Model.RefreshAsync();
        Assert.True(rig.Model.IsVisible);
        var linksBefore = rig.Gateway.LinkCalls;

        await rig.Model.RenewCommand.ExecuteAsync(null);

        Assert.Equal(linksBefore + 1, rig.Gateway.LinkCalls);
        Assert.False(rig.Model.IsVisible);
        Assert.Equal(rig.Clock.GetUtcNow(), rig.Activation.Record!.LastValidatedUtc);
        Assert.Equal(Now, rig.Activation.Record.ActivatedUtc);
        Assert.Equal(rig.Gateway.AccountId, rig.Activation.Record.AccountId);
    }

    [Fact]
    public async Task Renewing_an_expired_connection_works_and_clears_the_expired_state()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(45));
        await rig.Service.RevalidateAsync(force: true, CancellationToken.None);
        await rig.Model.RefreshAsync();
        Assert.True(rig.Model.IsExpired);

        await rig.Model.RenewCommand.ExecuteAsync(null);

        Assert.False(rig.Model.IsVisible);
        Assert.NotNull(rig.Credentials.Credential);
    }

    [Fact]
    public async Task Without_network_renewing_never_opens_the_browser_and_keeps_the_banner()
    {
        var rig = await Rig.ActivatedAsync(networkAvailable: false);
        rig.Clock.Advance(TimeSpan.FromDays(25));
        await rig.Model.RefreshAsync();
        var linksBefore = rig.Gateway.LinkCalls;

        await rig.Model.RenewCommand.ExecuteAsync(null);

        Assert.Equal(linksBefore, rig.Gateway.LinkCalls);
        Assert.True(rig.Model.IsVisible);
        Assert.Contains("Sem Internet", rig.Model.Message);
        Assert.NotNull(rig.Activation.Record);
    }

    [Fact]
    public async Task Refusing_the_consent_in_the_browser_keeps_the_banner_and_the_activation()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(25));
        await rig.Model.RefreshAsync();
        rig.Gateway.LinkCancelled = true;

        await rig.Model.RenewCommand.ExecuteAsync(null);

        Assert.True(rig.Model.IsVisible);
        Assert.Contains("Recusaste", rig.Model.Message);
        Assert.NotNull(rig.Activation.Record);
    }

    [Fact]
    public async Task While_waiting_for_the_browser_the_action_is_disabled_and_can_be_cancelled()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(25));
        await rig.Model.RefreshAsync();
        rig.Gateway.Hold = new TaskCompletionSource();

        var running = rig.Model.RenewCommand.ExecuteAsync(null);
        await rig.Gateway.Started.Task;

        Assert.True(rig.Model.IsBusy);
        Assert.False(rig.Model.CanRenew);
        Assert.Equal("A aguardar o browser…", rig.Model.ActionLabel);
        rig.Model.CancelCommand.Execute(null);
        await running;

        Assert.False(rig.Model.IsBusy);
        Assert.True(rig.Model.IsVisible);
        Assert.Contains("cancelada", rig.Model.Message);
        Assert.NotNull(rig.Activation.Record);
    }

    [Fact]
    public async Task Renewing_with_another_account_is_refused_and_the_activation_is_withdrawn()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(25));
        await rig.Model.RefreshAsync();
        rig.Gateway.AccountId = Guid.NewGuid();
        var lost = 0;
        rig.Model.ActivationLost += (_, _) => lost++;

        await rig.Model.RenewCommand.ExecuteAsync(null);

        Assert.Equal(1, lost);
        Assert.Null(rig.Activation.Record);
        Assert.Null(rig.Credentials.Credential);
        Assert.False(rig.Model.IsVisible);
    }

    [Fact]
    public void The_banner_never_asks_for_or_exposes_credentials_or_secrets()
    {
        var names = typeof(ConnectionRenewalViewModel).GetProperties().Select(property => property.Name);

        Assert.DoesNotContain(names, name => name.Contains("Palavra-passe", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Token", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Code", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Revogação explícita com o cofre aberto (decisão 2) e falhas de rede (nunca bloqueiam) ----

    [Fact]
    public async Task An_explicit_server_revocation_with_the_vault_open_locks_it_and_asks_for_activation_again()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Gateway.ProfileRejected = true;
        rig.Clock.Advance(TimeSpan.FromDays(2));

        await rig.Revalidator.RunAsync();

        Assert.Equal(["lock", "hide", "show-activation"], rig.Calls.Take(3));
        Assert.Equal(1, rig.ActivationShown);
        Assert.Null(rig.Activation.Record);
        Assert.Contains("show-window", rig.Calls);
        Assert.DoesNotContain("exit", rig.Calls);
    }

    [Fact]
    public async Task If_the_user_gives_up_activating_after_a_revocation_the_application_exits()
    {
        var rig = await Rig.ActivatedAsync();
        rig.ActivationSucceeds = false;
        rig.Gateway.ProfileRejected = true;
        rig.Clock.Advance(TimeSpan.FromDays(2));

        await rig.Revalidator.RunAsync();

        Assert.Contains("lock", rig.Calls);
        Assert.Contains("exit", rig.Calls);
        Assert.DoesNotContain("show-window", rig.Calls);
    }

    [Fact]
    public async Task Network_failures_and_an_expired_connection_never_lock_the_vault()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Gateway.ProfileUnavailable = true;
        rig.Clock.Advance(TimeSpan.FromDays(2));
        await rig.Revalidator.RunAsync();

        rig.Clock.Advance(TimeSpan.FromDays(60)); // ligação expirada: só sugere renovar
        await rig.Revalidator.RunAsync();

        Assert.DoesNotContain("lock", rig.Calls);
        Assert.DoesNotContain("hide", rig.Calls);
        Assert.Equal(0, rig.ActivationShown);
        Assert.NotNull(rig.Activation.Record);
        Assert.True(rig.Model.IsExpired);
    }

    [Fact]
    public async Task Revalidation_refreshes_the_banner_so_it_appears_without_restarting()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Clock.Advance(TimeSpan.FromDays(26));

        await rig.Revalidator.RunAsync();

        Assert.True(rig.Model.IsVisible);
    }

    // ---- Revisão .NET de 2026-11-18 (I6): exceções na revalidação e ficheiro de ativação perdido ----

    private const string SyntheticSecretMessage = "mensagem-sintetica-que-nao-pode-ir-para-o-log";

    [Fact]
    public async Task A_lost_activation_file_without_internet_locks_the_vault_and_asks_to_reactivate_without_deleting_anything()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Activation.Record = null;
        rig.Gateway.ProfileUnavailable = true;

        await rig.Revalidator.RunAsync();

        Assert.Equal(["lock", "hide", "show-activation-lost", "show-window"], rig.Calls);
        Assert.NotNull(rig.Credentials.Credential);
        Assert.DoesNotContain("exit", rig.Calls);
    }

    [Fact]
    public async Task A_lost_activation_file_is_adopted_silently_when_the_account_connection_is_still_confirmed_online()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Activation.Record = null;

        await rig.Revalidator.RunAsync();

        Assert.DoesNotContain("lock", rig.Calls);
        Assert.NotNull(rig.Activation.Record);
        Assert.Equal(rig.Gateway.AccountId, rig.Activation.Record.AccountId);
    }

    [Fact]
    public async Task If_the_user_gives_up_after_a_lost_activation_file_the_application_exits()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Activation.Record = null;
        rig.Gateway.ProfileUnavailable = true;
        rig.ActivationSucceeds = false;

        await rig.Revalidator.RunAsync();

        Assert.Equal(["lock", "hide", "show-activation-lost", "exit"], rig.Calls);
    }

    [Fact]
    public async Task A_corrupted_activation_file_on_disk_counts_as_lost_and_blocks_until_reactivated()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new PocketVault.Infrastructure.Accounts.WindowsDpapiDesktopActivationStore(Path.Combine(directory, "activation.bin"));
            var rig = new Rig(store: store);
            Assert.Equal(DesktopActivationAttempt.Activated, await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None));
            await File.WriteAllBytesAsync(Path.Combine(directory, "activation.bin"), [1, 2, 3, 4, 5]);
            rig.Gateway.ProfileUnavailable = true;

            await rig.Revalidator.RunAsync();

            Assert.Equal(["lock", "hide", "show-activation-lost", "show-window"], rig.Calls);
            Assert.True(File.Exists(Path.Combine(directory, "activation.bin")));
        }
        finally { if (Directory.Exists(directory)) TestDirectory.Delete(directory); }
    }

    [Fact]
    public async Task An_unexpected_exception_from_the_gateway_never_escapes_never_locks_and_is_logged_without_its_message()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Gateway.ProfileFailure = new System.Net.Http.HttpRequestException(SyntheticSecretMessage);
        rig.Clock.Advance(TimeSpan.FromDays(2));

        await rig.Revalidator.RunAsync();

        Assert.DoesNotContain("lock", rig.Calls);
        Assert.NotNull(rig.Activation.Record);
        var log = Assert.Single(rig.Logs);
        Assert.Contains(nameof(System.Net.Http.HttpRequestException), log);
        Assert.DoesNotContain(SyntheticSecretMessage, log);
    }

    [Fact]
    public async Task Any_non_fatal_exception_type_is_contained()
    {
        foreach (var failure in new Exception[] { new InvalidDataException(SyntheticSecretMessage), new FormatException(SyntheticSecretMessage),
            new System.Security.Cryptography.CryptographicException(SyntheticSecretMessage), new TaskCanceledException(SyntheticSecretMessage) })
        {
            var rig = await Rig.ActivatedAsync();
            rig.Gateway.ProfileFailure = failure;
            rig.Clock.Advance(TimeSpan.FromDays(2));

            await rig.Revalidator.RunAsync();

            Assert.DoesNotContain("lock", rig.Calls);
            Assert.DoesNotContain(SyntheticSecretMessage, Assert.Single(rig.Logs));
        }
    }

    [Fact]
    public async Task A_failing_banner_refresh_does_not_stop_the_explicit_revocation_from_locking_the_vault()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Gateway.ProfileRejected = true;
        rig.Clock.Advance(TimeSpan.FromDays(2));
        rig.AfterFailure = new InvalidDataException(SyntheticSecretMessage);

        await rig.Revalidator.RunAsync();

        Assert.Equal(["lock", "hide", "show-activation"], rig.Calls.Take(3));
        Assert.All(rig.Logs, entry => Assert.DoesNotContain(SyntheticSecretMessage, entry));
    }

    [Fact]
    public async Task A_failure_while_locking_still_hides_the_window_and_asks_for_activation()
    {
        var rig = await Rig.ActivatedAsync();
        rig.LockFailure = new InvalidDataException(SyntheticSecretMessage);

        await rig.Revalidator.HandleRevokedAsync();

        Assert.Equal(["lock", "hide", "show-activation", "show-window"], rig.Calls.Take(4));
        Assert.All(rig.Logs, entry => Assert.DoesNotContain(SyntheticSecretMessage, entry));
    }

    [Fact]
    public async Task A_failed_run_does_not_leave_the_reentrancy_guard_stuck()
    {
        var rig = await Rig.ActivatedAsync();
        rig.Gateway.ProfileFailure = new System.Net.Http.HttpRequestException(SyntheticSecretMessage);
        rig.Clock.Advance(TimeSpan.FromDays(2));
        await rig.Revalidator.RunAsync();

        rig.Gateway.ProfileFailure = null;
        rig.Gateway.ProfileRejected = true;
        await rig.Revalidator.RunAsync();

        Assert.Contains("lock", rig.Calls);
    }

    [Fact]
    public async Task The_lost_and_revoked_activation_screens_say_the_vault_was_not_deleted_and_unsaved_changes_were_discarded()
    {
        var rig = new Rig();
        foreach (var reason in new[] { ActivationReason.Lost, ActivationReason.Revoked })
        {
            var model = new ActivationViewModel(rig.Service, () => false, "Synthetic device", reason);
            await model.InitializeAsync();
            Assert.Contains("não foi apagado", model.Message);
            Assert.Contains("não guardadas", model.Message);
            Assert.DoesNotContain("sync", model.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Without_internet_the_lost_activation_screen_explains_that_internet_is_needed_and_the_vault_is_kept()
    {
        var rig = new Rig();
        var model = new ActivationViewModel(rig.Service, () => false, "Synthetic device", ActivationReason.Lost);
        await model.InitializeAsync();
        Assert.Equal(ActivationViewState.Required, model.State);

        await model.ActivateCommand.ExecuteAsync(null);

        Assert.Equal(ActivationViewState.NoNetwork, model.State);
        Assert.Contains("Internet", model.Message);
        Assert.Contains("não foi apagado", model.Message);
        Assert.Equal(0, rig.Gateway.LinkCalls);
    }

    private sealed class Rig
    {
        private readonly ActivationRevalidator _revalidator;

        public Rig(bool networkAvailable = true, IDesktopActivationStore? store = null)
        {
            Gateway.Clock = Clock;
            Account = new DesktopAccountService(new Endpoints(), Credentials, Gateway, Clock);
            Service = new DesktopActivationService(Account, store ?? Activation, Clock);
            Model = new ConnectionRenewalViewModel(Service, () => networkAvailable, "Synthetic device");
            _revalidator = new ActivationRevalidator(Service,
                lockVault: () => { Calls.Add("lock"); return LockFailure is null ? Task.CompletedTask : Task.FromException(LockFailure); },
                hideWindow: () => Calls.Add("hide"),
                showActivation: () => { ActivationShown++; Calls.Add("show-activation"); return ActivationSucceeds; },
                showWindow: () => Calls.Add("show-window"),
                exit: () => { Calls.Add("exit"); return Task.CompletedTask; },
                afterRevalidation: () => AfterFailure is null ? Model.RefreshAsync() : Task.FromException(AfterFailure),
                showActivationAfterLoss: () => { ActivationShown++; Calls.Add("show-activation-lost"); return ActivationSucceeds; },
                log: Logs.Add,
                lossConfirmationDelay: TimeSpan.Zero);
        }

        public static async Task<Rig> ActivatedAsync(bool networkAvailable = true)
        {
            var rig = new Rig(networkAvailable);
            Assert.Equal(DesktopActivationAttempt.Activated, await rig.Service.ActivateAsync("Synthetic device", CancellationToken.None));
            return rig;
        }

        public Clock Clock { get; } = new(Now);
        public Credentials Credentials { get; } = new();
        public Gateway Gateway { get; } = new(Now);
        public Activation Activation { get; } = new();
        public DesktopAccountService Account { get; }
        public DesktopActivationService Service { get; }
        public ConnectionRenewalViewModel Model { get; }
        public ActivationRevalidator Revalidator => _revalidator;
        public List<string> Calls { get; } = [];
        public List<string> Logs { get; } = [];
        public Exception? LockFailure { get; set; }
        public Exception? AfterFailure { get; set; }
        public int ActivationShown { get; private set; }
        public bool ActivationSucceeds { get; set; } = true;
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public void Advance(TimeSpan span) => _now += span;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class Activation : IDesktopActivationStore
    {
        public DesktopActivationRecord? Record { get; set; }
        public Task<DesktopActivationRecord?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Record);
        public Task SaveAsync(DesktopActivationRecord record, CancellationToken cancellationToken) { Record = record; return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken) { Record = null; return Task.CompletedTask; }
    }

    private sealed class Endpoints : IDesktopServerEndpointStore
    {
        private static readonly DesktopServerEndpoint Endpoint = new(new Uri("https://cloud.example.test/"));
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult<DesktopServerEndpoint?>(Endpoint);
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

    /// <summary>Gateway sintético: cada ligação nova vale 30 dias a contar do relógio (como o servidor), não de uma data fixa.</summary>
    private sealed class Gateway(DateTimeOffset start) : IDesktopAccountGateway
    {
        public Clock? Clock { get; set; }
        public Guid AccountId { get; set; } = Guid.NewGuid();
        public int LinkCalls { get; private set; }
        public bool LinkCancelled { get; set; }
        public bool ProfileUnavailable { get; set; }
        public bool ProfileRejected { get; set; }
        public Exception? ProfileFailure { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<DesktopAccountCredential> LinkAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken)
        {
            LinkCalls++;
            Started.TrySetResult();
            if (LinkCancelled) throw new AccountAuthorizationCancelledException();
            if (Hold is { } hold) await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new DesktopAccountCredential(deviceId, new string('B', 43), (Clock?.GetUtcNow() ?? start) + TimeSpan.FromDays(30));
        }

        public Task<DesktopAccountProfile> GetProfileAsync(DesktopAccountCredential credential, CancellationToken cancellationToken)
        {
            if (ProfileFailure is not null) return Task.FromException<DesktopAccountProfile>(ProfileFailure);
            if (ProfileRejected) return Task.FromException<DesktopAccountProfile>(new AccountCredentialRejectedException());
            if (ProfileUnavailable) return Task.FromException<DesktopAccountProfile>(new AccountGatewayUnavailableException());
            return Task.FromResult(new DesktopAccountProfile(AccountId, credential.DeviceId, null, "synthetic@example.invalid", true,
                "Synthetic device", start, credential.ExpiresUtc));
        }

        public Task<DesktopFamilySnapshot> GetFamilyAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) =>
            Task.FromResult(new DesktopFamilySnapshot("none", null, null, null, [], []));
        public Task RevokeAsync(DesktopAccountCredential credential, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
