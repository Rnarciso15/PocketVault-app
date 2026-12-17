// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Application.Onboarding;
using PocketVault.Application.Privacy;
using PocketVault.Infrastructure.Onboarding;
using PocketVault.Infrastructure.Privacy;

namespace PocketVault.UnitTests;

/// <summary>
/// Tutorial inicial do Desktop (ADR-0084, T1 a T4): seis passos do guia partilhado com a Web, «Saltar» sempre possível,
/// cada escolha só muda a definição correspondente e estado local por dispositivo.
/// </summary>
public sealed class OnboardingViewModelTests
{
    private static readonly string[] Ids = ["account", "timings", "backup", "extension", "logos", "summary"];

    private sealed class MemoryStore : IOnboardingStateStore
    {
        public OnboardingOutcome Value { get; set; } = OnboardingOutcome.Pending;
        public bool FailOnSave { get; set; }
        public int Saves { get; private set; }
        public OnboardingOutcome Load() => Value;
        public void Save(OnboardingOutcome outcome) { if (FailOnSave) throw new IOException("sintético"); Saves++; Value = outcome; }
    }

    private sealed class MemoryLogos : ISiteLogosPreferenceStore
    {
        public bool Enabled { get; set; }
        public bool FailOnSave { get; set; }
        public int Saves { get; private set; }
        public bool Load() => Enabled;
        public void Save(bool enabled) { if (FailOnSave) throw new IOException("sintético"); Saves++; Enabled = enabled; }
    }

    private sealed class FakeHost : IOnboardingHost
    {
        public int AutoLockMinutes { get; set; } = 5;
        public int ClipboardSeconds { get; set; } = 30;
        public IReadOnlyList<int> AllowedMinutes { get; } = [1, 5, 15, 30];
        public IReadOnlyList<int> AllowedClipboardSeconds { get; } = [10, 20, 30, 60, 120];
        public bool ApplySucceeds { get; set; } = true;
        public List<(int Minutes, int Seconds)> Applied { get; } = [];
        public List<string> Navigated { get; } = [];
        public int HelpOpened { get; private set; }
        public Task<bool> ApplyTimingsAsync(int minutes, int clipboardSeconds, CancellationToken cancellationToken)
        {
            Applied.Add((minutes, clipboardSeconds));
            if (ApplySucceeds) { AutoLockMinutes = minutes; ClipboardSeconds = clipboardSeconds; }
            return Task.FromResult(ApplySucceeds);
        }
        public void Navigate(string page) => Navigated.Add(page);
        public void OpenExtensionHelp() => HelpOpened++;
    }

    private static (OnboardingViewModel Model, MemoryStore State, MemoryLogos Logos, FakeHost Host) Create(Func<CancellationToken, Task<OnboardingMode>>? mode = null)
    {
        var state = new MemoryStore(); var logos = new MemoryLogos(); var host = new FakeHost();
        var model = new OnboardingViewModel(state, logos, mode);
        model.Attach(host);
        model.Start();
        return (model, state, logos, host);
    }

    private static async Task GoTo(OnboardingViewModel model, string id)
    {
        while (model.Current.Id != id) { Assert.False(model.IsLastStep); model.NotNowCommand.Execute(null); await Task.Yield(); }
    }

    [Fact]
    public void The_guide_has_the_six_steps_of_the_plan_in_order_and_starts_on_the_first()
    {
        var (model, _, _, _) = Create();

        Assert.Equal(Ids, model.Steps.Select(step => step.Id));
        Assert.Equal("Passo 1 de 6", model.StepCounter);
        Assert.Equal(0, model.CurrentIndex);
        Assert.False(model.CanGoBack);
        Assert.False(model.PreviousCommand.CanExecute(null));
        Assert.Equal("Proteger o acesso", model.Current.Title);
        Assert.Equal(OnboardingGuide.Default.Steps.Select(step => step.Title), model.Steps.Select(step => step.Title));
        Assert.Equal(OnboardingGuide.Default.Steps.Select(step => step.Body), model.Steps.Select(step => step.Body));
    }

    [Fact]
    public void Steps_adapt_to_the_mode_with_the_same_ids_titles_and_bodies()
    {
        var local = OnboardingViewModel.StepsFor(OnboardingMode.LocalVault);

        Assert.Contains("Authenticator", local[0].Note, StringComparison.Ordinal);
        Assert.Equal(local, OnboardingViewModel.DefaultSteps);
        foreach (var step in local)
            Assert.DoesNotMatch(@"ativa(ção|r) online|ativado online|sincronização (ativa|disponível)", step.Title + " " + step.Body + " " + step.Note);
    }

    [Fact]
    public void Every_guide_text_is_pt_PT_informal_and_follows_the_glossary()
    {
        var all = string.Join(' ', OnboardingGuide.Default.Steps.SelectMany(step =>
            new[] { step.Title, step.Body, step.Foot }.Concat(step.Notes.Values)));

        Assert.DoesNotMatch(@"(?i)\b(você|confirme|tente|escreva|inicie|clique|entradas?|sync|encript\w*|credenciais)\b", all);
        Assert.Contains("palavra-passe", all, StringComparison.Ordinal);
        Assert.Equal(["local"], OnboardingGuide.Default.DesktopModes);
        foreach (var step in OnboardingGuide.Default.Steps)
            foreach (var mode in OnboardingGuide.Default.DesktopModes) Assert.True(step.Notes.ContainsKey(mode), $"{step.Id} sem nota para {mode}");
    }

    [Fact]
    public async Task Refreshing_the_mode_swaps_the_notes_and_restarts_and_a_failing_provider_keeps_them()
    {
        var (model, _, _, _) = Create(_ => Task.FromResult(OnboardingMode.LocalVault));
        model.NotNowCommand.Execute(null);

        await model.RefreshModeAsync();

        Assert.Equal(0, model.CurrentIndex);
        Assert.Equal(OnboardingViewModel.StepsFor(OnboardingMode.LocalVault), model.Steps);

        var failing = new OnboardingViewModel(new MemoryStore(), new MemoryLogos(), _ => throw new InvalidOperationException("sintético"));
        await failing.RefreshModeAsync();
        Assert.Equal(OnboardingViewModel.DefaultSteps, failing.Steps);
    }

    [Fact]
    public async Task Skip_works_on_every_step_and_records_skipped()
    {
        for (var step = 0; step < Ids.Length; step++)
        {
            var (model, state, _, _) = Create();
            await GoTo(model, Ids[step]);
            OnboardingOutcome? closed = null;
            model.Closed += (_, outcome) => closed = outcome;

            Assert.True(model.SkipCommand.CanExecute(null));
            model.SkipCommand.Execute(null);

            Assert.Equal(OnboardingOutcome.Skipped, state.Value);
            Assert.Equal(OnboardingOutcome.Skipped, closed);
        }
    }

    [Fact]
    public async Task Going_through_every_step_with_not_now_changes_no_setting_and_completes()
    {
        var (model, state, logos, host) = Create();
        OnboardingOutcome? closed = null;
        model.Closed += (_, outcome) => closed = outcome;

        for (var index = 0; index < Ids.Length - 1; index++) model.NotNowCommand.Execute(null);
        Assert.True(model.IsLastStep);
        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.Empty(host.Applied);
        Assert.Empty(host.Navigated);
        Assert.Equal(0, host.HelpOpened);
        Assert.Equal(0, logos.Saves);
        Assert.False(logos.Enabled);
        Assert.Equal(OnboardingOutcome.Completed, state.Value);
        Assert.Equal(OnboardingOutcome.Completed, closed);
    }

    [Fact]
    public async Task Previous_goes_back_and_the_primary_button_of_the_last_step_finishes()
    {
        var (model, _, _, _) = Create();
        model.NotNowCommand.Execute(null);
        Assert.True(model.PreviousCommand.CanExecute(null));
        model.PreviousCommand.Execute(null);
        Assert.Equal(0, model.CurrentIndex);

        await GoTo(model, "summary");
        Assert.Equal("Concluir", model.PrimaryLabel);
        Assert.False(model.ShowNotNow);
    }

    [Fact]
    public async Task Account_backup_and_extension_open_the_existing_flows_and_move_on()
    {
        var (model, _, _, host) = Create();

        Assert.Equal("Abrir a Segurança", model.PrimaryLabel);
        await model.PrimaryCommand.ExecuteAsync(null);
        await GoTo(model, "backup");
        Assert.Equal("Fazer cópia agora", model.PrimaryLabel);
        await model.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal("extension", model.Current.Id);
        Assert.Equal("Ver como instalar", model.PrimaryLabel);
        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(["Segurança", "Backups"], host.Navigated);
        Assert.Equal(1, host.HelpOpened);
        Assert.Equal("logos", model.Current.Id);
    }

    [Fact]
    public async Task The_timings_step_shows_the_current_values_and_saves_only_when_the_user_changes_them()
    {
        var (model, _, _, host) = Create();
        await GoTo(model, "timings");

        Assert.Equal(5, model.SelectedMinutes);
        Assert.Equal(30, model.SelectedClipboardSeconds);
        Assert.Equal([1, 5, 15, 30], model.AllowedMinutes);
        Assert.Equal([10, 20, 30, 60, 120], model.AllowedClipboardSeconds);
        // Sem alterações, o botão principal só avança (nunca fica desativado): «Seguinte», sem «Agora não».
        Assert.Equal("Seguinte", model.PrimaryLabel);
        Assert.False(model.ShowNotNow);

        model.SelectedMinutes = 15;
        Assert.True(model.ShowNotNow);
        Assert.True(model.PrimaryCommand.CanExecute(null));
        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal([(15, 30)], host.Applied);
        Assert.Equal("backup", model.Current.Id);
    }

    [Fact]
    public async Task A_timing_that_cannot_be_saved_keeps_the_step_and_says_so()
    {
        var (model, _, _, host) = Create();
        host.ApplySucceeds = false;
        await GoTo(model, "timings");
        model.SelectedClipboardSeconds = 10;

        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal("timings", model.Current.Id);
        Assert.Equal(OnboardingGuide.Default.SaveFailed, model.Message);
        Assert.Equal(5, host.AutoLockMinutes);
        Assert.Equal(30, host.ClipboardSeconds);
    }

    [Fact]
    public async Task Leaving_and_returning_to_the_timings_step_discards_an_unsaved_choice()
    {
        var (model, _, _, host) = Create();
        await GoTo(model, "timings");
        model.SelectedMinutes = 30;

        model.NotNowCommand.Execute(null);
        model.PreviousCommand.Execute(null);

        Assert.Equal(5, model.SelectedMinutes);
        Assert.Empty(host.Applied);
    }

    [Fact]
    public async Task Site_logos_are_off_by_default_and_only_the_user_choice_turns_them_on()
    {
        var (model, _, logos, _) = Create();
        await GoTo(model, "logos");

        Assert.False(logos.Enabled);
        Assert.False(model.SiteLogosEnabled);
        Assert.Equal("Mostrar logos", model.PrimaryLabel);
        Assert.True(model.ShowNotNow);
        Assert.Equal(0, logos.Saves);
        Assert.Contains("Está desligado até escolheres", model.Current.Body, StringComparison.Ordinal);
        Assert.Contains("não passa pelos servidores do PocketVault", model.Current.Body, StringComparison.Ordinal);
        Assert.Contains("só fica guardada", model.Current.Foot, StringComparison.Ordinal);

        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.True(logos.Enabled);
        Assert.Equal(1, logos.Saves);
        Assert.Equal("summary", model.Current.Id);
        Assert.Contains("Logos dos sites: ligados", model.SummaryLines);
    }

    [Fact]
    public async Task With_logos_on_the_action_turns_them_off_and_not_now_keeps_them()
    {
        var (model, _, logos, _) = Create();
        logos.Enabled = true;
        model.Start();
        await GoTo(model, "logos");

        Assert.Equal("Desligar logos", model.PrimaryLabel);
        model.NotNowCommand.Execute(null);
        Assert.True(logos.Enabled);

        model.PreviousCommand.Execute(null);
        await model.PrimaryCommand.ExecuteAsync(null);
        Assert.False(logos.Enabled);
        Assert.Contains("Logos dos sites: desligados", model.SummaryLines);
    }

    [Fact]
    public async Task A_logos_choice_that_cannot_be_saved_keeps_the_step_and_changes_nothing()
    {
        var (model, _, logos, _) = Create();
        logos.FailOnSave = true;
        await GoTo(model, "logos");

        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal("logos", model.Current.Id);
        Assert.Equal(OnboardingGuide.Default.SaveFailed, model.Message);
        Assert.False(logos.Enabled);
        Assert.False(model.SiteLogosEnabled);
    }

    [Fact]
    public async Task The_summary_lists_the_current_values()
    {
        var (model, _, _, host) = Create();
        host.AutoLockMinutes = 15; host.ClipboardSeconds = 60;
        model.Start();
        await GoTo(model, "summary");

        Assert.Equal(
            ["Bloqueio automático: 15 minutos", "Limpeza da área de transferência: 60 segundos", "Logos dos sites: desligados"],
            model.SummaryLines);
    }

    [Fact]
    public void Locking_the_vault_closes_the_assistant_without_recording_an_answer()
    {
        var (model, state, _, _) = Create();
        OnboardingOutcome? closed = null;
        model.Closed += (_, outcome) => closed = outcome;

        model.DismissForLock();

        Assert.Equal(OnboardingOutcome.Pending, closed);
        Assert.Equal(0, state.Saves);
        Assert.True(model.ShouldShowAutomatically);
    }

    [Theory]
    [InlineData(OnboardingOutcome.Pending, true)]
    [InlineData(OnboardingOutcome.Completed, false)]
    [InlineData(OnboardingOutcome.Skipped, false)]
    public void It_only_shows_automatically_while_this_device_has_not_answered(OnboardingOutcome stored, bool expected) =>
        Assert.Equal(expected, new OnboardingViewModel(new MemoryStore { Value = stored }, new MemoryLogos()).ShouldShowAutomatically);

    [Fact]
    public async Task Reopening_restarts_from_the_first_step_even_after_an_answer()
    {
        var (model, state, _, _) = Create();
        state.Value = OnboardingOutcome.Skipped;
        await GoTo(model, "backup");

        model.Start();

        Assert.Equal(0, model.CurrentIndex);
        Assert.False(model.CanGoBack);
    }

    [Fact]
    public void A_state_that_cannot_be_saved_never_blocks_closing()
    {
        var model = new OnboardingViewModel(new MemoryStore { FailOnSave = true }, new MemoryLogos());
        var closed = false;
        model.Closed += (_, _) => closed = true;

        model.SkipCommand.Execute(null);

        Assert.True(closed);
    }

    [Fact]
    public async Task Without_a_host_the_action_steps_just_move_on_and_change_nothing()
    {
        var model = new OnboardingViewModel(new MemoryStore(), new MemoryLogos());
        model.Start();

        await model.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal("timings", model.Current.Id);
    }

    [Fact]
    public void The_json_state_files_round_trip_and_treat_missing_or_corrupt_files_as_the_default()
    {
        var directory = Path.Combine(Path.GetTempPath(), "pv-onboarding-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(directory, "config", "onboarding.json");
            var store = new JsonOnboardingStateFile(path);
            Assert.Equal(OnboardingOutcome.Pending, store.Load());
            store.Save(OnboardingOutcome.Skipped);
            Assert.Equal(OnboardingOutcome.Skipped, store.Load());
            store.Save(OnboardingOutcome.Completed);
            Assert.Equal(OnboardingOutcome.Completed, new JsonOnboardingStateFile(path).Load());
            File.WriteAllText(path, "{ not json");
            Assert.Equal(OnboardingOutcome.Pending, store.Load());

            var logosPath = Path.Combine(directory, "config", "site-logos.json");
            var logos = new JsonSiteLogosPreferenceFile(logosPath);
            Assert.False(logos.Load());
            logos.Save(true);
            Assert.True(new JsonSiteLogosPreferenceFile(logosPath).Load());
            logos.Save(false);
            Assert.False(logos.Load());
            File.WriteAllText(logosPath, "{ not json");
            Assert.False(logos.Load());
            File.WriteAllText(logosPath, "{\"enabled\":true,\"extra\":\"" + new string('x', 2000) + "\"}");
            Assert.False(logos.Load());
        }
        finally { if (Directory.Exists(directory)) TestDirectory.Delete(directory); }
    }

    [Fact]
    public async Task The_shell_requests_the_assistant_once_after_the_first_unlock_and_again_from_settings()
    {
        var state = new MemoryStore();
        var onboarding = new OnboardingViewModel(state, new MemoryLogos());
        await using var fixture = new PresentationFixture(onboarding: onboarding);
        var requests = 0;
        fixture.Shell.OnboardingRequested += (_, _) => requests++;

        Assert.Equal(UnlockOutcome.Unlocked, await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only"));
        Assert.Equal(1, requests);

        onboarding.SkipCommand.Execute(null);
        fixture.Shell.ShowOnboardingCommand.Execute(null);
        Assert.Equal(2, requests);
        Assert.Equal(0, onboarding.CurrentIndex);
        Assert.False(onboarding.ShouldShowAutomatically);
    }

    [Fact]
    public async Task The_shell_host_applies_timings_through_the_security_settings_and_navigates_the_existing_pages()
    {
        var onboarding = new OnboardingViewModel(new MemoryStore(), new MemoryLogos());
        await using var fixture = new PresentationFixture(onboarding: onboarding);
        Assert.Equal(UnlockOutcome.Unlocked, await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only"));
        onboarding.Start();

        await onboarding.PrimaryCommand.ExecuteAsync(null);
        await GoTo(onboarding, "timings");
        onboarding.SelectedMinutes = 15;
        onboarding.SelectedClipboardSeconds = 60;
        await onboarding.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(15, fixture.Shell.Security.Minutes);
        Assert.Equal(60, fixture.Shell.Security.ClipboardClearAfterSeconds);
        Assert.Equal("backup", onboarding.Current.Id);
        await onboarding.PrimaryCommand.ExecuteAsync(null);
        await Task.Yield();
        Assert.Equal("Backups", fixture.Shell.Section);
    }
}
