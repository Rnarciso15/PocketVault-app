// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Updates;

public sealed record UpdateRelease(
    string Version,
    string Channel,
    string Architecture,
    Uri PackageUri,
    long PackageLength,
    string Sha256,
    string ReleaseNotes);

public sealed record UpdateDownloadProgress(long BytesReceived, long TotalBytes);

public enum UpdateCheckState
{
    Available,
    Current,
    Unavailable
}

public sealed record UpdateCheckResult(UpdateCheckState State, UpdateRelease? Release);

/// <summary>Falha prevista ao consultar ou validar o feed público de atualizações.</summary>
public sealed class UpdateFeedUnavailableException : Exception
{
    public UpdateFeedUnavailableException() : base("O feed de atualizações está indisponível.") { }
}
