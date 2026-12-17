// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Updates;

public sealed class DesktopUpdateService(IUpdateFeed feed)
{
    private readonly IUpdateFeed _feed = feed ?? throw new ArgumentNullException(nameof(feed));

    public async Task<UpdateCheckResult> CheckAsync(string installedVersion, CancellationToken cancellationToken)
    {
        if (!SemanticVersion.TryParse(installedVersion, out var current))
            return new UpdateCheckResult(UpdateCheckState.Unavailable, null);

        UpdateRelease? release;
        try
        {
            release = await _feed.CheckAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (UpdateFeedUnavailableException)
        {
            return new UpdateCheckResult(UpdateCheckState.Unavailable, null);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (release is null) return new UpdateCheckResult(UpdateCheckState.Current, null);
        if (release.Channel != "stable" || release.Architecture != "win-x64"
            || !SemanticVersion.TryParse(release.Version, out var offered)
            || offered.IsPrerelease || offered.CompareTo(current) <= 0)
            return new UpdateCheckResult(UpdateCheckState.Unavailable, null);

        return new UpdateCheckResult(UpdateCheckState.Available, release);
    }
}
