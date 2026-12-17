// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Windows;
using PocketVault.Core.Persistence;
using System.Text;
using System.Text.Json;
using PocketVault.Infrastructure.Windows;

namespace PocketVault.UnitTests;

/// <summary>
/// What PocketVault is allowed to leave on a computer, and what it must put back.
/// </summary>
/// <remarks>
/// A machine that has not answered the question gets nothing. The tests use real files in a temporary
/// folder (Start Menu and Desktop redirected; the real ones are never touched) rather than mocking the shell.
/// </remarks>
public sealed class WindowsIntegrationPlannerTests
{
    private static InstallationLocation At(string path, string? serial = "1234-ABCD") => new(path, serial, "PEN");

    private static IntegrationState Integrated(string path, string? serial = "1234-ABCD", string? desktop = null) => new(
        IntegrationState.CurrentSchemaVersion, IntegrationMode.Integrated, DateTimeOffset.UnixEpoch,
        path, serial, "PEN", @"C:\menu\PocketVault.lnk", desktop, @"C:\local\PocketVault.ico", "PocketVault.Portable");

    [Fact]
    public void AComputerThatWasNeverAskedIsNotConfigured()
    {
        var status = WindowsIntegrationPlanner.Decide(null, At(@"E:\PocketVault"), false, false, false);

        Assert.Equal(IntegrationDecision.NotConfigured, status.Decision);
        Assert.False(status.IsIntegrated);
    }

    [Fact]
    public void AComputerThatDeclinedIsNeverOfferedAgain()
    {
        var declined = IntegrationState.Declined(DateTimeOffset.UnixEpoch);

        var status = WindowsIntegrationPlanner.Decide(declined, At(@"E:\PocketVault"), false, false, false);

        Assert.Equal(IntegrationDecision.Declined, status.Decision);
    }

    [Fact]
    public void NothingIsTouchedWhenTheShortcutStillDescribesReality()
    {
        var status = WindowsIntegrationPlanner.Decide(Integrated(@"E:\PocketVault"), At(@"E:\PocketVault"), true, true, false);

        Assert.Equal(IntegrationDecision.UpToDate, status.Decision);
    }

    [Fact]
    public void ADifferentDriveLetterIsRepaired()
    {
        // The case the whole design exists for: same pen, different computer, different letter.
        var status = WindowsIntegrationPlanner.Decide(Integrated(@"E:\PocketVault"), At(@"F:\PocketVault"), true, true, false);

        Assert.Equal(IntegrationDecision.NeedsRepair, status.Decision);
        Assert.Contains("mudou de pasta", status.Reason!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RunningFromAnotherPenIsRepairedAndSaidSo()
    {
        var status = WindowsIntegrationPlanner.Decide(Integrated(@"E:\PocketVault", serial: "1111-1111"),
            At(@"E:\PocketVault", serial: "2222-2222"), true, true, false);

        Assert.Equal(IntegrationDecision.NeedsRepair, status.Decision);
        Assert.Contains("outra localização", status.Reason!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ADeletedStartMenuShortcutIsRepaired()
    {
        var status = WindowsIntegrationPlanner.Decide(Integrated(@"E:\PocketVault"), At(@"E:\PocketVault"), false, true, false);

        Assert.Equal(IntegrationDecision.NeedsRepair, status.Decision);
    }

    [Fact]
    public void ADeletedIconIsRepaired()
    {
        var status = WindowsIntegrationPlanner.Decide(Integrated(@"E:\PocketVault"), At(@"E:\PocketVault"), true, false, false);

        Assert.Equal(IntegrationDecision.NeedsRepair, status.Decision);
    }

    [Fact]
    public void ADesktopShortcutIsOnlyMissedWhenItWasAskedFor()
    {
        var withDesktop = Integrated(@"E:\PocketVault", desktop: @"C:\desktop\PocketVault.lnk");

        Assert.Equal(IntegrationDecision.NeedsRepair,
            WindowsIntegrationPlanner.Decide(withDesktop, At(@"E:\PocketVault"), true, true, false).Decision);
        Assert.Equal(IntegrationDecision.UpToDate,
            WindowsIntegrationPlanner.Decide(Integrated(@"E:\PocketVault"), At(@"E:\PocketVault"), true, true, false).Decision);
    }

    [Fact]
    public void StateFromAnotherVersionIsLeftAlone()
    {
        // Repairing it would mean rewriting it in this version's shape and losing whatever a
        // newer one had recorded.
        var future = Integrated(@"E:\PocketVault") with { SchemaVersion = 99 };

        Assert.Equal(IntegrationDecision.UpToDate, WindowsIntegrationPlanner.Decide(future, At(@"F:\PocketVault"), false, false, false).Decision);
    }

    [Fact]
    public void OlderIntegrationStateIsUpgradedByRepair()
    {
        var previous = Integrated(@"E:\PocketVault") with { SchemaVersion = IntegrationState.CurrentSchemaVersion - 1 };

        Assert.Equal(IntegrationDecision.NeedsRepair,
            WindowsIntegrationPlanner.Decide(previous, At(@"E:\PocketVault"), true, true, false).Decision);
    }

    [Fact]
    public void APathThatOnlyDiffersByATrailingSeparatorIsTheSamePath()
    {
        var status = WindowsIntegrationPlanner.Decide(Integrated(@"E:\PocketVault\"), At(@"E:\PocketVault"), true, true, false);

        Assert.Equal(IntegrationDecision.UpToDate, status.Decision);
    }
}

public sealed class WindowsIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pv-integration-" + Guid.NewGuid().ToString("N"));
    private readonly string _install, _local, _startMenu, _desktop, _startup;

    public WindowsIntegrationTests()
    {
        _install = Path.Combine(_root, "pen", "PocketVault");
        _local = Path.Combine(_root, "local");
        _startMenu = Path.Combine(_root, "startmenu");
        _desktop = Path.Combine(_root, "desktop");
        _startup = Path.Combine(_root, "startup");
        foreach (var path in new[] { _install, _startMenu, _desktop, _startup }) Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(_install, WindowsIntegration.ExecutableName), "not really an executable");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); } catch (IOException) { }
    }

    private WindowsIntegration Integration(string? install = null) => new(
        iconSource: () => new MemoryStream(Encoding.ASCII.GetBytes("synthetic icon bytes")),
        installPath: install ?? _install, localRoot: _local, startMenuFolder: _startMenu, desktopFolder: _desktop,
        clock: () => DateTimeOffset.UnixEpoch, startupFolder: _startup);

    [Fact]
    public void DefaultIntegrationStateAndIconPathsComeFromTheSharedAppDataResolver()
    {
        var integration = new WindowsIntegration();

        Assert.Equal(AppDataVaultPaths.ResolveUnderRoot(WindowsIntegration.StateFileName), integration.StatePath);
        Assert.Equal(AppDataVaultPaths.ResolveUnderRoot(WindowsIntegration.IconFileName), integration.IconPath);
        AppDataVaultPaths.EnsureUnderRoot(integration.StatePath);
        AppDataVaultPaths.EnsureUnderRoot(integration.IconPath);
    }

    [Fact]
    public async Task AcceptingCreatesTheShortcutTheIconAndTheState()
    {
        var integration = Integration();

        var outcome = await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: false));

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.True(File.Exists(integration.StartMenuShortcutPath));
        Assert.True(File.Exists(integration.IconPath));
        Assert.True(File.Exists(integration.StatePath));
        Assert.False(File.Exists(integration.DesktopShortcutPath));

        var state = integration.ReadState()!;
        Assert.Equal(IntegrationMode.Integrated, state.Mode);
        Assert.Equal(_install, state.InstallPath);
        Assert.Equal("PocketVault.Portable", state.AppUserModelId);
        Assert.Equal(IntegrationDecision.UpToDate, integration.Inspect().Decision);
    }

    [Fact]
    public async Task TheShortcutPointsAtTheExecutableOnThePen()
    {
        var integration = Integration();
        await integration.ApplyAsync(new IntegrationRequest(false));

        // Read back through the shell, not through the file bytes: this is what Windows will do.
        var target = ReadShortcutTarget(integration.StartMenuShortcutPath);

        Assert.Equal(Path.Combine(_install, WindowsIntegration.ExecutableName), target, ignoreCase: true);
    }

    [Fact]
    public async Task TheIconIsLocalSoTheEntrySurvivesThePenBeingUnplugged()
    {
        var integration = Integration();
        await integration.ApplyAsync(new IntegrationRequest(false));

        var state = integration.ReadState()!;

        Assert.Equal(integration.IconPath, state.IconPath);
        Assert.StartsWith(_local, state.IconPath!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_install, state.IconPath!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheDesktopShortcutIsOptionalInBothDirections()
    {
        var integration = Integration();

        await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: true));
        Assert.True(File.Exists(integration.DesktopShortcutPath));
        Assert.NotNull(integration.ReadState()!.DesktopShortcut);

        // Unchecking it has to take the shortcut away, not merely stop creating new ones.
        await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: false));
        Assert.False(File.Exists(integration.DesktopShortcutPath));
        Assert.Null(integration.ReadState()!.DesktopShortcut);
    }

    [Fact]
    public async Task StartupShortcutIsCreatedRepairedAndRemovedFromTheUserStartupFolder()
    {
        var integration = Integration();

        var created = await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: false, CreateStartupShortcut: true));

        Assert.True(created.Succeeded, created.Message);
        Assert.True(File.Exists(integration.StartupShortcutPath));
        Assert.Equal(integration.StartupShortcutPath, integration.ReadState()!.StartupShortcut);
        Assert.Equal(IntegrationDecision.UpToDate, integration.Inspect().Decision);

        File.Delete(integration.StartupShortcutPath);
        Assert.Equal(IntegrationDecision.NeedsRepair, integration.Inspect().Decision);
        Assert.True((await integration.RepairAsync()).Succeeded);
        Assert.True(File.Exists(integration.StartupShortcutPath));

        Assert.True((await integration.ApplyAsync(new IntegrationRequest(false, false))).Succeeded);
        Assert.False(File.Exists(integration.StartupShortcutPath));
        Assert.Null(integration.ReadState()!.StartupShortcut);
    }

    [Fact]
    public async Task StartupShortcutCollisionIsPreservedAndDoesNotPartiallyIntegrate()
    {
        var integration = Integration();
        const string sentinel = "user-owned startup file";
        await File.WriteAllTextAsync(integration.StartupShortcutPath, sentinel);

        var outcome = await integration.ApplyAsync(new IntegrationRequest(false, true));

        Assert.False(outcome.Succeeded);
        Assert.Equal(sentinel, await File.ReadAllTextAsync(integration.StartupShortcutPath));
        Assert.False(File.Exists(integration.StartMenuShortcutPath));
        Assert.False(File.Exists(integration.StatePath));
    }

    [Fact]
    public async Task RemovingIntegrationPreservesAnUnrecordedStartupShortcut()
    {
        var integration = Integration();
        const string sentinel = "user-owned startup file";
        await File.WriteAllTextAsync(integration.StartupShortcutPath, sentinel);
        Assert.True((await integration.ApplyAsync(new IntegrationRequest(false, false))).Succeeded);

        await integration.RemoveAsync();

        Assert.Equal(sentinel, await File.ReadAllTextAsync(integration.StartupShortcutPath));
    }

    [Fact]
    public async Task UntrustedRecordedStartupPathCannotDeleteAFileOutsideTheStartupFolder()
    {
        var integration = Integration();
        var outside = Path.Combine(_root, "keep-me.txt");
        Directory.CreateDirectory(_local);
        await File.WriteAllTextAsync(outside, "synthetic sentinel");
        var state = new IntegrationState(IntegrationState.CurrentSchemaVersion, IntegrationMode.Integrated,
            DateTimeOffset.UnixEpoch, _install, null, null, integration.StartMenuShortcutPath,
            null, integration.IconPath, "PocketVault.Portable", outside);
        await File.WriteAllTextAsync(integration.StatePath, JsonSerializer.Serialize(state));

        await integration.ApplyAsync(new IntegrationRequest(false, false));

        Assert.Equal("synthetic sentinel", await File.ReadAllTextAsync(outside));
        Assert.Equal(IntegrationDecision.UpToDate, integration.Inspect().Decision);
    }

    [Fact]
    public async Task AMovedPenIsRepairedToItsNewLetter()
    {
        var integration = Integration();
        await integration.ApplyAsync(new IntegrationRequest(false));

        // The same pen, mounted somewhere else. Nothing else about the computer changed.
        var moved = Path.Combine(_root, "pen-on-f", "PocketVault");
        Directory.CreateDirectory(moved);
        File.WriteAllText(Path.Combine(moved, WindowsIntegration.ExecutableName), "not really an executable");
        var afterMove = Integration(moved);

        Assert.Equal(IntegrationDecision.NeedsRepair, afterMove.Inspect().Decision);
        var outcome = await afterMove.RepairAsync();

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(IntegrationDecision.UpToDate, afterMove.Inspect().Decision);
        Assert.Equal(Path.Combine(moved, WindowsIntegration.ExecutableName), ReadShortcutTarget(afterMove.StartMenuShortcutPath), ignoreCase: true);
        Assert.Equal(moved, afterMove.ReadState()!.InstallPath);
    }

    [Fact]
    public async Task RepairKeepsTheDesktopShortcutChoice()
    {
        var integration = Integration();
        await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: true));
        File.Delete(integration.StartMenuShortcutPath);

        await integration.RepairAsync();

        Assert.True(File.Exists(integration.StartMenuShortcutPath));
        Assert.True(File.Exists(integration.DesktopShortcutPath));
    }

    [Fact]
    public async Task RepairRefusesToIntegrateAComputerThatNeverAgreed()
    {
        // Repair runs unattended at startup, so it must never create a shortcut on a new machine.
        var integration = Integration();

        var outcome = await integration.RepairAsync();

        Assert.False(outcome.Succeeded);
        Assert.False(File.Exists(integration.StartMenuShortcutPath));
        Assert.False(File.Exists(integration.StatePath));
    }

    [Fact]
    public async Task RepairDoesNothingOnAComputerThatDeclined()
    {
        var integration = Integration();
        await integration.DeclineAsync();

        var outcome = await integration.RepairAsync();

        Assert.False(outcome.Succeeded);
        Assert.False(File.Exists(integration.StartMenuShortcutPath));
    }

    [Fact]
    public async Task DecliningRecordsThePreferenceAndNothingElse()
    {
        var integration = Integration();

        await integration.DeclineAsync();

        var state = integration.ReadState()!;
        Assert.Equal(IntegrationMode.Declined, state.Mode);
        Assert.Null(state.InstallPath);
        Assert.Null(state.VolumeSerial);
        Assert.Null(state.StartMenuShortcut);
        // Nothing about where the vault is may reach a machine that was told no.
        Assert.DoesNotContain("pen", File.ReadAllText(integration.StatePath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RemovingTakesBackEverythingItCreated()
    {
        var integration = Integration();
        await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: true));

        var outcome = await integration.RemoveAsync();

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.False(File.Exists(integration.StartMenuShortcutPath));
        Assert.False(File.Exists(integration.DesktopShortcutPath));
        Assert.False(File.Exists(integration.IconPath));
        Assert.False(File.Exists(integration.StatePath));
        Assert.False(Directory.Exists(_local));
        Assert.Equal(IntegrationDecision.NotConfigured, integration.Inspect().Decision);
    }

    [Fact]
    public async Task RemovingStillWorksWhenTheStateFileIsGone()
    {
        // %LocalAppData% cleaned by hand: the shortcuts would be orphans the application cannot reach.
        var integration = Integration();
        await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: true));
        File.Delete(integration.StatePath);

        await integration.RemoveAsync();

        Assert.False(File.Exists(integration.StartMenuShortcutPath));
        Assert.False(File.Exists(integration.DesktopShortcutPath));
    }

    [Fact]
    public async Task NothingIsWrittenWhenThereIsNoPocketVaultToPointAt()
    {
        File.Delete(Path.Combine(_install, WindowsIntegration.ExecutableName));
        var integration = Integration();

        var outcome = await integration.ApplyAsync(new IntegrationRequest(false));

        Assert.False(outcome.Succeeded);
        Assert.False(File.Exists(integration.StartMenuShortcutPath));
        Assert.False(File.Exists(integration.StatePath));
    }

    [Fact]
    public async Task TheStateFileNeverDescribesTheVault()
    {
        var integration = Integration();
        await integration.ApplyAsync(new IntegrationRequest(CreateDesktopShortcut: true));

        var written = File.ReadAllText(integration.StatePath);
        using var document = JsonDocument.Parse(written);

        // Whitelist rather than blacklist: a future field slips past "does not contain vault".
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "SchemaVersion", "Mode", "UpdatedUtc", "InstallPath", "VolumeSerial", "VolumeLabel",
            "StartMenuShortcut", "DesktopShortcut", "IconPath", "AppUserModelId", "StartupShortcut"
        };
        foreach (var property in document.RootElement.EnumerateObject())
            Assert.Contains(property.Name, allowed);
    }

    private static string? ReadShortcutTarget(string shortcutPath)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try
        {
            var shortcut = shell.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, [shortcutPath]);
            return shortcut?.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }
}

/// <summary>
/// A regra que o utilizador impôs: num computador novo, nada acontece sem resposta.
/// </summary>
/// <remarks>
/// A reparação corre sozinha ao arranque e partilha o objeto do convite, pelo que tem de ser incapaz de criar uma integração.
/// </remarks>
public sealed class WindowsIntegrationViewModelTests
{
    private sealed class FakeIntegration(IntegrationDecision decision) : PocketVault.Application.Windows.IWindowsIntegration
    {
        public IntegrationDecision Decision { get; set; } = decision;
        public int Applied, Repaired, Removed, Declined;
        public bool LastDesktopShortcut;
        public bool LastStartupShortcut;

        public IntegrationStatus Inspect() => new(Decision);
        public IntegrationState? ReadState() => Decision is IntegrationDecision.UpToDate or IntegrationDecision.NeedsRepair
            ? new IntegrationState(IntegrationState.CurrentSchemaVersion, IntegrationMode.Integrated, DateTimeOffset.UnixEpoch)
            : null;

        public Task<IntegrationOutcome> ApplyAsync(IntegrationRequest request, CancellationToken cancellationToken = default)
        {
            Applied++; LastDesktopShortcut = request.CreateDesktopShortcut; LastStartupShortcut = request.CreateStartupShortcut; Decision = IntegrationDecision.UpToDate;
            return Task.FromResult(new IntegrationOutcome(true, "feito"));
        }

        public Task<IntegrationOutcome> RepairAsync(CancellationToken cancellationToken = default)
        {
            Repaired++;
            if (Decision != IntegrationDecision.NeedsRepair) return Task.FromResult(new IntegrationOutcome(false, "nada para reparar"));
            Decision = IntegrationDecision.UpToDate;
            return Task.FromResult(new IntegrationOutcome(true, "reparado"));
        }

        public Task<IntegrationOutcome> RemoveAsync(CancellationToken cancellationToken = default)
        {
            Removed++; Decision = IntegrationDecision.NotConfigured;
            return Task.FromResult(new IntegrationOutcome(true, "removido"));
        }

        public Task<IntegrationOutcome> DeclineAsync(CancellationToken cancellationToken = default)
        {
            Declined++; Decision = IntegrationDecision.Declined;
            return Task.FromResult(new IntegrationOutcome(true, "não voltamos a perguntar"));
        }
    }

    private sealed class DeferredShortcutIntegration : PocketVault.Application.Windows.IWindowsIntegration
    {
        public IntegrationDecision Decision { get; set; } = IntegrationDecision.UpToDate;
        public readonly List<(bool Choice, TaskCompletionSource<IntegrationOutcome> Completion)> Calls = [];
        public readonly TaskCompletionSource SecondCallStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource RemoveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<IntegrationOutcome> RemoveCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource RepairStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<IntegrationOutcome> RepairCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Removed;
        public IntegrationStatus Inspect() => new(Decision);
        public IntegrationState? ReadState() => Decision is IntegrationDecision.UpToDate or IntegrationDecision.NeedsRepair
            ? new(IntegrationState.CurrentSchemaVersion, IntegrationMode.Integrated, DateTimeOffset.UnixEpoch)
            : null;
        public Task<IntegrationOutcome> ApplyAsync(IntegrationRequest request, CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<IntegrationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            Calls.Add((request.CreateDesktopShortcut, completion));
            if (Calls.Count == 2) SecondCallStarted.TrySetResult();
            return completion.Task;
        }
        public async Task<IntegrationOutcome> RepairAsync(CancellationToken cancellationToken = default)
        {
            RepairStarted.TrySetResult();
            var result = await RepairCompletion.Task;
            if (result.Succeeded) Decision = IntegrationDecision.UpToDate;
            return result;
        }
        public async Task<IntegrationOutcome> RemoveAsync(CancellationToken cancellationToken = default)
        {
            Removed++;
            RemoveStarted.TrySetResult();
            var result = await RemoveCompletion.Task;
            if (result.Succeeded) Decision = IntegrationDecision.NotConfigured;
            return result;
        }
        public Task<IntegrationOutcome> DeclineAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static PocketVault.App.Presentation.WindowsIntegrationViewModel ViewModel(FakeIntegration integration) => new(integration);

    [Fact]
    public void TheOfferAppearsOnlyOnAComputerThatNeverAnswered()
    {
        Assert.True(ViewModel(new FakeIntegration(IntegrationDecision.NotConfigured)).ShowOffer);
        Assert.False(ViewModel(new FakeIntegration(IntegrationDecision.Declined)).ShowOffer);
        Assert.False(ViewModel(new FakeIntegration(IntegrationDecision.UpToDate)).ShowOffer);
        Assert.False(ViewModel(new FakeIntegration(IntegrationDecision.NeedsRepair)).ShowOffer);
    }

    [Fact]
    public async Task NotNowHidesTheOfferWithoutWritingAnything()
    {
        var integration = new FakeIntegration(IntegrationDecision.NotConfigured);
        var viewModel = ViewModel(integration);

        await viewModel.DismissCommand.ExecuteAsync();

        Assert.False(viewModel.ShowOffer);
        Assert.Equal(0, integration.Declined);
        Assert.Equal(0, integration.Applied);
    }

    [Fact]
    public async Task OnlyNeverAskWritesTheRefusalDown()
    {
        var integration = new FakeIntegration(IntegrationDecision.NotConfigured);
        var viewModel = ViewModel(integration);

        await viewModel.NeverAskCommand.ExecuteAsync();

        Assert.Equal(1, integration.Declined);
        Assert.False(viewModel.ShowOffer);
    }

    [Fact]
    public async Task AcceptingIntegratesAndTheOfferDoesNotComeBack()
    {
        var integration = new FakeIntegration(IntegrationDecision.NotConfigured);
        var viewModel = ViewModel(integration);

        await viewModel.IntegrateCommand.ExecuteAsync();

        Assert.Equal(1, integration.Applied);
        Assert.False(integration.LastDesktopShortcut);
        Assert.True(viewModel.IsIntegrated);
        Assert.False(viewModel.ShowOffer);
    }

    [Fact]
    public async Task StartupChoiceIsOnlyAppliedAfterExplicitIntegration()
    {
        var integration = new FakeIntegration(IntegrationDecision.NotConfigured);
        var viewModel = ViewModel(integration);
        viewModel.StartupShortcut = true;

        Assert.Equal(0, integration.Applied);
        await viewModel.IntegrateCommand.ExecuteAsync();

        Assert.True(integration.LastStartupShortcut);
        Assert.True(viewModel.StartupShortcut);
    }

    [Fact]
    public async Task StartupRepairNeverIntegratesAComputerOnItsOwn()
    {
        // O teste que interessa: a reparação corre sem ninguém carregar em nada.
        foreach (var decision in new[] { IntegrationDecision.NotConfigured, IntegrationDecision.Declined, IntegrationDecision.UpToDate })
        {
            var integration = new FakeIntegration(decision);

            await ViewModel(integration).RepairIfNeededAsync();

            Assert.Equal(0, integration.Repaired);
            Assert.Equal(0, integration.Applied);
        }
    }

    [Fact]
    public async Task StartupRepairFixesAnIntegrationThatAlreadyExists()
    {
        var integration = new FakeIntegration(IntegrationDecision.NeedsRepair);
        var viewModel = ViewModel(integration);

        await viewModel.RepairIfNeededAsync();

        Assert.Equal(1, integration.Repaired);
        Assert.True(viewModel.IsIntegrated);
    }

    [Fact]
    public async Task RemovingDoesNotImmediatelyAskAgain()
    {
        var integration = new FakeIntegration(IntegrationDecision.UpToDate);
        var viewModel = ViewModel(integration);

        await viewModel.RemoveCommand.ExecuteAsync();

        Assert.Equal(1, integration.Removed);
        Assert.False(viewModel.IsIntegrated);
        Assert.False(viewModel.ShowOffer);
        Assert.False(viewModel.DesktopShortcut);
    }

    [Fact]
    public void TheDesktopCheckboxDoesNothingBeforeIntegrating()
    {
        var integration = new FakeIntegration(IntegrationDecision.NotConfigured);
        var viewModel = ViewModel(integration);

        viewModel.DesktopShortcut = true;

        Assert.Equal(0, integration.Applied);
        Assert.True(viewModel.DesktopShortcut);
    }

    [Fact]
    public async Task Rapid_desktop_shortcut_changes_are_applied_in_order_and_last_choice_wins()
    {
        var integration = new DeferredShortcutIntegration();
        var viewModel = new PocketVault.App.Presentation.WindowsIntegrationViewModel(integration);
        var becameIdle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.IsBusy) && !viewModel.IsBusy) becameIdle.TrySetResult();
        };

        viewModel.DesktopShortcut = true;
        viewModel.DesktopShortcut = false;

        Assert.Single(integration.Calls);
        Assert.True(integration.Calls[0].Choice);
        integration.Calls[0].Completion.SetResult(new IntegrationOutcome(true, "feito"));
        await integration.SecondCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(integration.Calls[1].Choice);
        integration.Calls[1].Completion.SetResult(new IntegrationOutcome(true, "feito"));
        await becameIdle.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new[] { true, false }, integration.Calls.Select(call => call.Choice));
        Assert.False(viewModel.DesktopShortcut);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task Changing_desktop_shortcut_while_removing_cannot_recreate_the_integration()
    {
        var integration = new DeferredShortcutIntegration();
        var viewModel = new PocketVault.App.Presentation.WindowsIntegrationViewModel(integration);
        var removal = viewModel.RemoveCommand.ExecuteAsync();
        await integration.RemoveStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        viewModel.DesktopShortcut = true;

        try
        {
            Assert.Empty(integration.Calls);
        }
        finally
        {
            integration.RemoveCompletion.SetResult(new IntegrationOutcome(true, "removido"));
            await removal;
        }

        Assert.False(viewModel.IsIntegrated);
        Assert.False(viewModel.DesktopShortcut);
    }

    [Fact]
    public async Task Startup_repair_disables_integration_commands_until_its_write_finishes()
    {
        var integration = new DeferredShortcutIntegration { Decision = IntegrationDecision.NeedsRepair };
        var viewModel = new PocketVault.App.Presentation.WindowsIntegrationViewModel(integration);
        var repair = viewModel.RepairIfNeededAsync();
        await integration.RepairStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.RemoveCommand.CanExecute(null));
        Assert.False(viewModel.IntegrateCommand.CanExecute(null));

        integration.RepairCompletion.SetResult(new IntegrationOutcome(true, "reparado"));
        await repair;
        Assert.False(viewModel.IsBusy);
        Assert.Equal(0, integration.Removed);
        Assert.Empty(integration.Calls);
    }

}

/// <summary>
/// A confirmação antes de remover, que existe por causa do que a remoção apanha a mais.
/// </summary>
public sealed class WindowsIntegrationRemovalConfirmationTests
{
    private sealed class FakeDialogs(bool answer) : PocketVault.App.IUiDialogService
    {
        public int Asked;
        public string? LastMessage;
        public Task<bool> ConfirmAsync(string message, string title = "Tens a certeza?", string confirmLabel = "Continuar")
        {
            Asked++; LastMessage = message;
            return Task.FromResult(answer);
        }
        public Task<PocketVault.App.DraftDecision> ResolveDraftAsync(string title = "PocketVault") => throw new NotSupportedException();
        public Task InformAsync(string message, string title = "PocketVault") => Task.CompletedTask;
        public Task<bool> AskAboutMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing) => throw new NotSupportedException();
        public Task ShowMissingDocumentsAsync(IReadOnlyList<PocketVault.Core.Vaults.MissingDocument> missing, Guid backupId, DateTimeOffset restoredUtc) => throw new NotSupportedException();
        public Task<string?> RequestMasterPasswordAsync(string reason) => throw new NotSupportedException();
        public Task<PocketVault.App.OpenOutsideDecision> AskAboutOpeningOutsideAsync(string fileName) => throw new NotSupportedException();
        public Task<string?> AskFolderNameAsync(string currentName, int entryCount) => throw new NotSupportedException();
    }

    private sealed class RecordingIntegration : PocketVault.Application.Windows.IWindowsIntegration
    {
        public int Removed;
        public IntegrationStatus Inspect() => new(Removed == 0 ? IntegrationDecision.UpToDate : IntegrationDecision.NotConfigured);
        public IntegrationState? ReadState() => null;
        public Task<IntegrationOutcome> ApplyAsync(IntegrationRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new IntegrationOutcome(true, ""));
        public Task<IntegrationOutcome> RepairAsync(CancellationToken cancellationToken = default) => Task.FromResult(new IntegrationOutcome(true, ""));
        public Task<IntegrationOutcome> RemoveAsync(CancellationToken cancellationToken = default) { Removed++; return Task.FromResult(new IntegrationOutcome(true, "removido")); }
        public Task<IntegrationOutcome> DeclineAsync(CancellationToken cancellationToken = default) => Task.FromResult(new IntegrationOutcome(true, ""));
    }

    [Fact]
    public async Task SayingNoToTheConfirmationRemovesNothing()
    {
        var integration = new RecordingIntegration();
        var dialogs = new FakeDialogs(answer: false);
        var viewModel = new PocketVault.App.Presentation.WindowsIntegrationViewModel(integration, dialogs: dialogs);

        await viewModel.RemoveCommand.ExecuteAsync();

        Assert.Equal(1, dialogs.Asked);
        Assert.Equal(0, integration.Removed);
        Assert.True(viewModel.IsIntegrated);
    }

    [Fact]
    public async Task ConfirmingRemoves()
    {
        var integration = new RecordingIntegration();
        var viewModel = new PocketVault.App.Presentation.WindowsIntegrationViewModel(integration, dialogs: new FakeDialogs(answer: true));

        await viewModel.RemoveCommand.ExecuteAsync();

        Assert.Equal(1, integration.Removed);
        Assert.False(viewModel.IsIntegrated);
    }

    [Fact]
    public async Task TheConfirmationWarnsAboutHandMadeShortcuts()
    {
        // A remoção apaga por nome conhecido e pode levar um atalho do utilizador: sem o aviso, a confirmação é um clique a mais.
        var dialogs = new FakeDialogs(answer: false);
        var viewModel = new PocketVault.App.Presentation.WindowsIntegrationViewModel(new RecordingIntegration(), dialogs: dialogs);

        await viewModel.RemoveCommand.ExecuteAsync();

        Assert.Contains("à mão", dialogs.LastMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheBadgeSaysWhichOfTheTwoStatesThisComputerIsIn()
    {
        var integrated = new PocketVault.App.Presentation.WindowsIntegrationViewModel(new RecordingIntegration());
        Assert.Equal("Integrado neste computador", integrated.StateBadge);

        var removed = new RecordingIntegration { Removed = 1 };
        Assert.Equal("Não integrado", new PocketVault.App.Presentation.WindowsIntegrationViewModel(removed).StateBadge);
    }
}
