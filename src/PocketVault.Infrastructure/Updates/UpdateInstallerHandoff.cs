// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Globalization;
using PocketVault.Application.Updates;

namespace PocketVault.Infrastructure.Updates;

public sealed class UpdateInstallerHandoff(
    UpdateSigningKeyRing keyRing,
    IUpdateProcessHost processHost,
    Func<Task> exitApplication) : IUpdateInstallerHandoff
{
    private static readonly TimeSpan HelperReadyTimeout = TimeSpan.FromSeconds(15);
    private readonly SignedUpdateManifestReader _reader = new(keyRing ?? throw new ArgumentNullException(nameof(keyRing)));
    private readonly IUpdateProcessHost _processHost = processHost ?? throw new ArgumentNullException(nameof(processHost));
    private readonly Func<Task> _exitApplication = exitApplication ?? throw new ArgumentNullException(nameof(exitApplication));

    public async Task StartApplyAsync(DownloadedUpdatePackage package, UpdateRelease release, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(release);
        cancellationToken.ThrowIfCancellationRequested();
        var verified = await UpdatePackageVerifier.VerifyAsync(release.Version, _reader, cancellationToken);
        await using var installerLock = verified.InstallerLock;
        if (!SameRelease(release, verified.Release)
            || !SamePath(package.InstallerPath, verified.Package.InstallerPath)
            || !SamePath(package.ManifestPath, verified.Package.ManifestPath)
            || !SamePath(package.SignaturePath, verified.Package.SignaturePath))
            throw new UpdateFeedUnavailableException();

        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable)) throw new UpdateFeedUnavailableException();
        var stagedHelper = UpdateHelperStager.Stage(executable, release.Version);
        var eventName = $"Local\\PocketVault.Update.Ready.{Guid.NewGuid():N}";
        using var readySignal = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
        var start = new ProcessStartInfo(stagedHelper)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(stagedHelper) ?? Environment.CurrentDirectory
        };
        start.ArgumentList.Add("--apply-update");
        start.ArgumentList.Add(release.Version);
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(eventName);

        var helperReady = false;
        try
        {
            helperReady = await _processHost.StartHelperAndWaitReadyAsync(start, readySignal, HelperReadyTimeout, cancellationToken);
            if (!helperReady) throw new UpdateFeedUnavailableException();
        }
        finally
        {
            if (!helperReady) UpdateHelperStager.Cleanup(stagedHelper);
        }
        await _exitApplication();
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static bool SameRelease(UpdateRelease left, UpdateRelease right) =>
        string.Equals(left.Version, right.Version, StringComparison.Ordinal)
        && string.Equals(left.Channel, right.Channel, StringComparison.Ordinal)
        && string.Equals(left.Architecture, right.Architecture, StringComparison.Ordinal)
        && Uri.Compare(left.PackageUri, right.PackageUri, UriComponents.AbsoluteUri, UriFormat.UriEscaped, StringComparison.Ordinal) == 0
        && left.PackageLength == right.PackageLength
        && string.Equals(left.Sha256, right.Sha256, StringComparison.Ordinal)
        && string.Equals(left.ReleaseNotes, right.ReleaseNotes, StringComparison.Ordinal);
}
