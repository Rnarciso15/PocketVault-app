// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Lifecycle;

public enum ApplicationOperationCriticality
{
    NonEssential,
    Critical
}

public sealed record ApplicationOperationOptions(
    string Name,
    ApplicationOperationCriticality Criticality,
    string? ExclusiveGroup = null)
{
    public static ApplicationOperationOptions NonEssential(string name) =>
        new(name, ApplicationOperationCriticality.NonEssential);

    public static ApplicationOperationOptions Critical(string name, string? exclusiveGroup = null) =>
        new(name, ApplicationOperationCriticality.Critical, exclusiveGroup);
}

public static class ApplicationOperationCatalog
{
    public const string BackupMutationGroup = "vault-backup-mutation";
    public const string SettingsMutationGroup = "security-settings-mutation";

    public static readonly ApplicationOperationOptions VaultRead = ApplicationOperationOptions.NonEssential("vault-read");
    public static readonly ApplicationOperationOptions VaultCreate = ApplicationOperationOptions.Critical("vault-create");
    public static readonly ApplicationOperationOptions VaultWrite = ApplicationOperationOptions.Critical("vault-write");

    /// <summary>Bulk import; separate from <see cref="VaultWrite"/> because it can hold a shutdown drain for minutes.</summary>
    public static readonly ApplicationOperationOptions VaultImport = ApplicationOperationOptions.Critical("vault-import");
    public static readonly ApplicationOperationOptions MasterPasswordChange = ApplicationOperationOptions.Critical("master-password-change");
    public static readonly ApplicationOperationOptions VaultUnlock = ApplicationOperationOptions.NonEssential("vault-unlock");
    public static readonly ApplicationOperationOptions BackupList = ApplicationOperationOptions.NonEssential("backup-list");
    public static readonly ApplicationOperationOptions BackupCreate = ApplicationOperationOptions.Critical("backup-create", BackupMutationGroup);
    public static readonly ApplicationOperationOptions BackupDelete = ApplicationOperationOptions.Critical("backup-delete", BackupMutationGroup);
    public static readonly ApplicationOperationOptions BackupRestore = ApplicationOperationOptions.Critical("backup-restore", BackupMutationGroup);
    public static readonly ApplicationOperationOptions DocumentRead = ApplicationOperationOptions.NonEssential("document-read");

    /// <summary>Importar, substituir, exportar e apagar. Crítica: mexe em ficheiros e em linhas.</summary>
    public static readonly ApplicationOperationOptions DocumentWrite = ApplicationOperationOptions.Critical("document-write");

    /// <summary>Recuperação de espaço dos `.pvdoc` órfãos, uma vez por sessão.</summary>
    /// <remarks>Apaga ficheiros mas é <b>não essencial</b>: interrompê-la não deixa estado a meio e o resto é tentado na sessão seguinte.</remarks>
    public static readonly ApplicationOperationOptions DocumentSweep = ApplicationOperationOptions.NonEssential("document-sweep");
    public static readonly ApplicationOperationOptions NoteRead = ApplicationOperationOptions.NonEssential("note-read");

    /// <summary>Critical, like an entry write: an abandoned save would lose what someone typed.</summary>
    public static readonly ApplicationOperationOptions NoteWrite = ApplicationOperationOptions.Critical("note-write");

    /// <summary>Ler e recalcular a marca de restauro incompleto; crítica porque interrompê-la deixaria a marca desatualizada.</summary>
    public static readonly ApplicationOperationOptions RestoreHealth = ApplicationOperationOptions.Critical("restore-health");
    public static readonly ApplicationOperationOptions SettingsLoad = ApplicationOperationOptions.NonEssential("settings-load");
    public static readonly ApplicationOperationOptions SettingsSave = ApplicationOperationOptions.Critical("settings-save", SettingsMutationGroup);
}

public sealed class ApplicationShuttingDownException : InvalidOperationException
{
    public ApplicationShuttingDownException() : base("The application is shutting down and cannot accept new operations.") { }
}

/// <summary>
/// Application-wide operation barrier. It does not own vault keys or replace
/// IVaultSession; it only controls admission, shutdown cancellation and draining.
/// </summary>
public interface IApplicationOperationCoordinator
{
    bool IsShuttingDown { get; }
    Task ExecuteAsync(ApplicationOperationOptions options, Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default);
    Task<T> ExecuteAsync<T>(ApplicationOperationOptions options, Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default);
    bool BeginShutdown();
    Task WaitForDrainAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Drains admitted work and then releases the session and the remaining services.
    /// </summary>
    /// <param name="drainTimeout">
    /// How long the drain may take before the release steps run anyway. <c>null</c> (no deadline)
    /// is the contract for a user-requested exit; after a volume loss a deadline is required,
    /// since the destination of every pending write is gone.
    /// </param>
    Task ShutdownAsync(Func<Task> releaseSessionAsync, Func<Task> releaseServicesAsync, TimeSpan? drainTimeout = null, CancellationToken cancellationToken = default);
}
