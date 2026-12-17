// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso

namespace PocketVault.Application.Windows;

/// <summary>What this computer was told to do, and nothing more.</summary>
public enum IntegrationMode
{
    /// <summary>Shortcuts exist and are kept working.</summary>
    Integrated,

    /// <summary>The user said not to ask again here. Written only when they choose it.</summary>
    Declined
}

/// <summary>
/// The whole of what PocketVault remembers about a computer.
/// </summary>
/// <remarks>
/// This file is the trace the application leaves on a machine the user may not own, so each field
/// earns its place: install path and volume serial enable repair; shortcut paths enable removal.
/// Nothing describes the vault. A declined computer stores only the mode and timestamp.
/// </remarks>
public sealed record IntegrationState(
    int SchemaVersion,
    IntegrationMode Mode,
    DateTimeOffset UpdatedUtc,
    string? InstallPath = null,
    string? VolumeSerial = null,
    string? VolumeLabel = null,
    string? StartMenuShortcut = null,
    string? DesktopShortcut = null,
    string? IconPath = null,
    string? AppUserModelId = null,
    string? StartupShortcut = null)
{
    public const int CurrentSchemaVersion = 2;

    public static IntegrationState Declined(DateTimeOffset now) =>
        new(CurrentSchemaVersion, IntegrationMode.Declined, now);
}

/// <summary>What the application should do about Windows integration right now.</summary>
public enum IntegrationDecision
{
    /// <summary>Nothing was ever decided on this computer. Offer, once, and do nothing else.</summary>
    NotConfigured,

    /// <summary>The user declined here. Never offer again unless they ask from Segurança.</summary>
    Declined,

    /// <summary>Integrated and correct. Touch nothing.</summary>
    UpToDate,

    /// <summary>Integrated, but the shortcut no longer matches reality. Repair silently.</summary>
    NeedsRepair
}

public sealed record IntegrationStatus(IntegrationDecision Decision, string? Reason = null)
{
    public bool IsIntegrated => Decision is IntegrationDecision.UpToDate or IntegrationDecision.NeedsRepair;
}

/// <summary>Where the pen is, as this machine currently sees it.</summary>
public sealed record InstallationLocation(string InstallPath, string? VolumeSerial, string? VolumeLabel);

/// <summary>
/// Decides whether the shortcuts still describe reality, without touching anything.
/// </summary>
/// <remarks>Separate from the shell work so every branch can be tested without COM or real files.</remarks>
public static class WindowsIntegrationPlanner
{
    public static IntegrationStatus Decide(IntegrationState? state, InstallationLocation current,
        bool startMenuShortcutExists, bool iconExists, bool desktopShortcutExists, bool startupShortcutExists = false)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (state is null) return new IntegrationStatus(IntegrationDecision.NotConfigured);
        if (state.Mode == IntegrationMode.Declined) return new IntegrationStatus(IntegrationDecision.Declined);

        // Um estado futuro fica intacto; um estado anterior é atualizado durante a reparação aprovada.
        if (state.SchemaVersion > IntegrationState.CurrentSchemaVersion)
            return new IntegrationStatus(IntegrationDecision.UpToDate, "estado escrito por outra versão");
        if (state.SchemaVersion < IntegrationState.CurrentSchemaVersion)
            return new IntegrationStatus(IntegrationDecision.NeedsRepair, "o estado da integração precisa de atualização");

        if (!startMenuShortcutExists) return new IntegrationStatus(IntegrationDecision.NeedsRepair, "o atalho do Menu Iniciar desapareceu");
        if (!iconExists) return new IntegrationStatus(IntegrationDecision.NeedsRepair, "o ícone local desapareceu");
        if (state.DesktopShortcut is not null && !desktopShortcutExists)
            return new IntegrationStatus(IntegrationDecision.NeedsRepair, "o atalho do Ambiente de Trabalho desapareceu");
        if (state.StartupShortcut is not null && !startupShortcutExists)
            return new IntegrationStatus(IntegrationDecision.NeedsRepair, "o arranque do Windows foi removido");

        if (!PathsMatch(state.InstallPath, current.InstallPath))
            return new IntegrationStatus(IntegrationDecision.NeedsRepair, "o PocketVault mudou de pasta");

        // A different volume serial means a different pen, not just a new drive letter.
        if (state.VolumeSerial is not null && current.VolumeSerial is not null &&
            !string.Equals(state.VolumeSerial, current.VolumeSerial, StringComparison.OrdinalIgnoreCase))
            return new IntegrationStatus(IntegrationDecision.NeedsRepair, "está a correr a partir de outra localização");

        return new IntegrationStatus(IntegrationDecision.UpToDate);
    }

    private static bool PathsMatch(string? left, string? right)
    {
        if (left is null || right is null) return false;
        return string.Equals(
            left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>What the user asked for when they accepted.</summary>
public sealed record IntegrationRequest(bool CreateDesktopShortcut, bool CreateStartupShortcut = false);

public sealed record IntegrationOutcome(bool Succeeded, string Message);

/// <summary>
/// Windows integration for this computer, entirely under the user's control.
/// </summary>
/// <remarks>Only <see cref="RepairAsync"/> may act without a fresh decision, and only where integration is already on record.</remarks>
public interface IWindowsIntegration
{
    /// <summary>Reads the recorded state and compares it with where the application is running from.</summary>
    IntegrationStatus Inspect();

    IntegrationState? ReadState();

    /// <summary>Creates the shortcuts, the local icon and the state file. Requires a decision.</summary>
    Task<IntegrationOutcome> ApplyAsync(IntegrationRequest request, CancellationToken cancellationToken = default);

    /// <summary>Brings existing shortcuts back in line. Does nothing where nothing was integrated.</summary>
    Task<IntegrationOutcome> RepairAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes every shortcut and every local file this integration created.</summary>
    Task<IntegrationOutcome> RemoveAsync(CancellationToken cancellationToken = default);

    /// <summary>Records that this computer is not to be asked again. Writes nothing else.</summary>
    Task<IntegrationOutcome> DeclineAsync(CancellationToken cancellationToken = default);
}
