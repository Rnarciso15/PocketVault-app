// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using PocketVault.Application.Updates;

namespace PocketVault.Infrastructure.Updates;

public enum UpdateInstallFailureReason
{
    None,
    ParentDidNotExit,
    UpdateCouldNotBeApplied
}

public sealed record UpdateInstallResult(bool Installed, UpdateInstallFailureReason FailureReason);

public sealed class UpdateInstallerHelper(UpdateSigningKeyRing keyRing, IUpdateProcessHost processHost)
{
    // O prazo limita apenas quanto tempo o auxiliar pode aguardar; nunca cancela a aplicação pai.
    internal static readonly TimeSpan ParentExitTimeout = TimeSpan.FromMinutes(10);
    private readonly SignedUpdateManifestReader _reader = new(keyRing ?? throw new ArgumentNullException(nameof(keyRing)));
    private readonly IUpdateProcessHost _processHost = processHost ?? throw new ArgumentNullException(nameof(processHost));

    public async Task<UpdateInstallResult> RunAsync(string[] arguments, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return Failed();
        if (!TryReadArguments(arguments, out var version, out var parentProcessId, out var readyEventName)) return Failed();
        try
        {
            using var readySignal = EventWaitHandle.OpenExisting(readyEventName);
            var parent = await _processHost.WaitForParentExitAsync(parentProcessId, ParentExitTimeout,
                () => readySignal.Set(), cancellationToken).ConfigureAwait(false);
            if (!parent.Exited)
                return new UpdateInstallResult(false, parent.TimedOut
                    ? UpdateInstallFailureReason.ParentDidNotExit
                    : UpdateInstallFailureReason.UpdateCouldNotBeApplied);
            if (string.IsNullOrWhiteSpace(parent.ExecutablePath)) return Failed();
            var installedExecutable = Path.GetFullPath(parent.ExecutablePath);
            if (!string.Equals(Path.GetFileName(installedExecutable), "PocketVault.App.exe", StringComparison.OrdinalIgnoreCase))
                return Failed();
            var installDirectory = Path.GetDirectoryName(installedExecutable) ?? Environment.CurrentDirectory;
            var verified = await UpdatePackageVerifier.VerifyAsync(version, _reader, cancellationToken).ConfigureAwait(false);
            var installed = false;
            await using (var installerLock = verified.InstallerLock)
            {
                var exitCode = await _processHost.RunInstallerAsync(verified.Package.InstallerPath, installDirectory, cancellationToken)
                    .ConfigureAwait(false);
                if (exitCode == 0)
                {
                    installed = _processHost.Relaunch(installedExecutable);
                }
            }
            return installed
                ? new UpdateInstallResult(true, UpdateInstallFailureReason.None)
                : Failed();
        }
        catch (OperationCanceledException)
        {
            return Failed();
        }
        catch (Exception)
        {
            return Failed();
        }
        finally { CleanupUpdateArtifacts(version); }
    }

    private static UpdateInstallResult Failed() => new(false, UpdateInstallFailureReason.UpdateCouldNotBeApplied);

    private static bool TryReadArguments(string[] arguments, out string version, out int parentProcessId, out string readyEventName)
    {
        version = "";
        parentProcessId = 0;
        readyEventName = "";
        if (arguments.Length != 4 || arguments[0] != "--apply-update"
            || !SemanticVersion.TryParse(arguments[1], out var parsed) || parsed.IsPrerelease
            || !int.TryParse(arguments[2], NumberStyles.None, CultureInfo.InvariantCulture, out parentProcessId)
            || parentProcessId <= 0 || parentProcessId == Environment.ProcessId
            || !arguments[3].StartsWith("Local\\PocketVault.Update.Ready.", StringComparison.Ordinal)
            || !Guid.TryParseExact(arguments[3]["Local\\PocketVault.Update.Ready.".Length..], "N", out _))
            return false;
        version = arguments[1];
        readyEventName = arguments[3];
        return true;
    }

    private static void CleanupUpdateArtifacts(string version)
    {
        try
        {
            var directory = UpdatePathGuard.EnsureVersionDirectory(version, create: false);
            foreach (var name in new[]
            {
                "PocketVaultSetup.exe", "PocketVaultSetup.exe.partial",
                "PocketVaultUpdate.json", "PocketVaultUpdate.json.partial",
                "PocketVaultUpdate.json.sig", "PocketVaultUpdate.json.sig.partial"
            })
            {
                var file = Path.Combine(directory, name);
                UpdatePathGuard.EnsureRegularFile(file);
                if (File.Exists(file)) File.Delete(file);
            }
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
        catch (Exception) { }
    }
}
