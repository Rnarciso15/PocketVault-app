// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Windows;
using PocketVault.Core.Persistence;
using System.Text.Json;

namespace PocketVault.Infrastructure.Windows;

/// <summary>Creates optional Windows shortcuts only after the user requests integration.</summary>
/// <remarks>
/// The integration state and icon are stored below the shared AppData root. Shortcuts point to
/// the current application path; moving the application requires repairing the shortcut. This
/// feature does not make the vault or its persistent data portable.
/// </remarks>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WindowsIntegration : IWindowsIntegration
{
    public const string ShortcutFileName = "PocketVault.lnk";
    public const string IconFileName = "PocketVault.ico";
    public const string StateFileName = "integration.json";
    public const string ExecutableName = "PocketVault.App.exe";
    private const string ShortcutDescription = "Cofre de palavras-passe offline";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _installPath;
    private readonly string _localRoot;
    private readonly string _startMenuFolder;
    private readonly string _desktopFolder;
    private readonly string _startupFolder;
    private readonly Func<Stream>? _iconSource;
    private readonly Func<DateTimeOffset> _clock;

    public WindowsIntegration(Func<Stream>? iconSource = null, string? installPath = null, string? localRoot = null,
        string? startMenuFolder = null, string? desktopFolder = null, Func<DateTimeOffset>? clock = null,
        string? startupFolder = null)
    {
        _installPath = Path.GetFullPath(installPath ?? AppContext.BaseDirectory);
        _localRoot = localRoot ?? Path.GetDirectoryName(AppDataVaultPaths.ResolveUnderRoot(StateFileName))!;
        _startMenuFolder = startMenuFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        _desktopFolder = desktopFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        _startupFolder = startupFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        _iconSource = iconSource;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Diz ao Windows que aplicação é este processo, antes de existir janela.
    /// </summary>
    /// <remarks>Não escreve nada e vale para qualquer computador: sem isto, o botão afixado e a janela aberta são coisas diferentes.</remarks>
    public static void DeclareProcessIdentity() => ShellLink.DeclareProcessIdentity();

    public string StatePath => Path.Combine(_localRoot, StateFileName);
    public string IconPath => Path.Combine(_localRoot, IconFileName);
    public string StartMenuShortcutPath => Path.Combine(_startMenuFolder, ShortcutFileName);
    public string DesktopShortcutPath => Path.Combine(_desktopFolder, ShortcutFileName);
    public string StartupShortcutPath => Path.Combine(_startupFolder, ShortcutFileName);
    private string ExecutablePath => Path.Combine(_installPath, ExecutableName);

    public IntegrationStatus Inspect()
    {
        var state = ReadState();
        var (serial, label) = ShellLink.DescribeVolume(_installPath);
        return WindowsIntegrationPlanner.Decide(state, new InstallationLocation(_installPath, serial, label),
            File.Exists(StartMenuShortcutPath), File.Exists(IconPath), File.Exists(DesktopShortcutPath), IsOwnedStartupShortcut(state));
    }

    public IntegrationState? ReadState()
    {
        try
        {
            return File.Exists(StatePath) ? JsonSerializer.Deserialize<IntegrationState>(File.ReadAllText(StatePath)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public Task<IntegrationOutcome> ApplyAsync(IntegrationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var state = ReadState();
        return Task.Run(() => Write(request.CreateDesktopShortcut, request.CreateStartupShortcut, state), cancellationToken);
    }

    public Task<IntegrationOutcome> RepairAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var state = ReadState();
        // Repair is the one action allowed without a fresh answer, so it must refuse to be the
        // action that creates an integration where none was agreed to.
        if (state is null || state.Mode != IntegrationMode.Integrated)
            return new IntegrationOutcome(false, "Não há integração para reparar neste computador.");
        return Write(state.DesktopShortcut is not null, state.StartupShortcut is not null, state);
    }, cancellationToken);

    public Task<IntegrationOutcome> RemoveAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var state = ReadState();
        var removed = 0;
        // The recorded paths first, because they are what this computer actually agreed to; then
        // the well-known ones, so an integration whose state file was lost can still be undone.
        var recordedStartupShortcut = IsOwnedStartupShortcut(state) ? state!.StartupShortcut : null;
        foreach (var path in new[] { state?.StartMenuShortcut, state?.DesktopShortcut, recordedStartupShortcut,
            StartMenuShortcutPath, DesktopShortcutPath, state?.IconPath, IconPath, StatePath })
            if (path is not null && Delete(path)) removed++;

        try
        {
            if (Directory.Exists(_localRoot) && !Directory.EnumerateFileSystemEntries(_localRoot).Any())
                Directory.Delete(_localRoot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }

        return new IntegrationOutcome(true, removed == 0
            ? "Não havia nada para remover neste computador."
            : "Integração removida. Os atalhos e o estado local foram apagados.");
    }, cancellationToken);

    public Task<IntegrationOutcome> DeclineAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        try
        {
            Directory.CreateDirectory(_localRoot);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(IntegrationState.Declined(_clock()), Json));
            return new IntegrationOutcome(true, "Não voltamos a perguntar neste computador.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new IntegrationOutcome(false, "Não foi possível guardar a preferência neste computador.");
        }
    }, cancellationToken);

    private IntegrationOutcome Write(bool desktopShortcut, bool startupShortcut, IntegrationState? previousState = null)
    {
        if (!File.Exists(ExecutablePath))
            return new IntegrationOutcome(false, "Não foi encontrado o PocketVault para onde apontar o atalho.");
        if (startupShortcut && File.Exists(StartupShortcutPath) && !IsOwnedStartupShortcut(previousState))
            return new IntegrationOutcome(false, "Já existe um ficheiro na pasta de arranque que o PocketVault não pode substituir.");

        try
        {
            Directory.CreateDirectory(_localRoot);

            // Keep the icon with this computer's integration state. The executable icon remains
            // a functional fallback if a separate icon cannot be written.
            var icon = WriteIcon();

            ShellLink.Create(StartMenuShortcutPath, ExecutablePath, _installPath, ShortcutDescription, icon ?? ExecutablePath, ShellLink.AppUserModelId);

            if (desktopShortcut)
                ShellLink.Create(DesktopShortcutPath, ExecutablePath, _installPath, ShortcutDescription, icon ?? ExecutablePath, ShellLink.AppUserModelId);
            else
                Delete(DesktopShortcutPath);

            if (startupShortcut)
                ShellLink.Create(StartupShortcutPath, ExecutablePath, _installPath, ShortcutDescription, icon ?? ExecutablePath, ShellLink.AppUserModelId);
            else if (IsOwnedStartupShortcut(previousState))
                Delete(StartupShortcutPath);

            var (serial, label) = ShellLink.DescribeVolume(_installPath);
            var state = new IntegrationState(
                IntegrationState.CurrentSchemaVersion, IntegrationMode.Integrated, _clock(),
                _installPath, serial, label,
                StartMenuShortcutPath, desktopShortcut ? DesktopShortcutPath : null,
                icon, ShellLink.AppUserModelId, startupShortcut ? StartupShortcutPath : null);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(state, Json));

            var destination = desktopShortcut ? "no Menu Iniciar e no Ambiente de Trabalho" : "na pesquisa e no Menu Iniciar";
            return new IntegrationOutcome(true, startupShortcut
                ? $"PocketVault ficou {destination} e vai iniciar com o Windows deste utilizador."
                : $"PocketVault ficou {destination} deste computador.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return new IntegrationOutcome(false, "Não foi possível criar o atalho neste computador.");
        }
    }

    private string? WriteIcon()
    {
        if (_iconSource is null) return File.Exists(IconPath) ? IconPath : null;
        try
        {
            using var source = _iconSource();
            using var target = new FileStream(IconPath, FileMode.Create, FileAccess.Write, FileShare.None);
            source.CopyTo(target);
            return IconPath;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // A shortcut with the executable's own icon is still a working shortcut; it just
            // loses its face when the pen is out.
            return File.Exists(IconPath) ? IconPath : null;
        }
    }

    private static bool Delete(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool IsKnownStartupShortcut(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(StartupShortcutPath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        { return false; }
    }

    private bool IsOwnedStartupShortcut(IntegrationState? state)
    {
        if (state is null || state.Mode != IntegrationMode.Integrated
            || string.IsNullOrWhiteSpace(state.InstallPath)
            || !IsKnownStartupShortcut(state.StartupShortcut)
            || !File.Exists(StartupShortcutPath))
            return false;

        try
        {
            var expectedTarget = Path.GetFullPath(Path.Combine(state.InstallPath, ExecutableName));
            var actualTarget = ShellLink.ReadTarget(StartupShortcutPath);
            return actualTarget is not null
                && string.Equals(Path.GetFullPath(actualTarget), expectedTarget, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        { return false; }
    }
}
