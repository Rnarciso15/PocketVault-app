// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Replica;

namespace PocketVault.Web.Infrastructure.Replica;

public static class EncryptedVaultReplicaPath
{
    public static bool TryResolve(string? configuredPath, out string path)
    {
        path = string.Empty;

        if (string.IsNullOrWhiteSpace(configuredPath) ||
            Path.IsPathRooted(configuredPath))
        {
            return false;
        }

        var baseDirectory = Path.GetFullPath(AppContext.BaseDirectory);
        var candidate = Path.GetFullPath(
            Path.Combine(baseDirectory, configuredPath));

        var baseWithSeparator = baseDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? baseDirectory
            : baseDirectory + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(baseWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        path = candidate;
        return true;
    }
}

/// <summary>
/// Development-only binding between the local, operator-configured encrypted replica and the
/// first-owner identity. The browser never supplies this value and Production never reads a replica.
/// </summary>
public static class DevelopmentVaultIdentity
{
    public static Guid RequireConfiguredReplicaVaultId(string? configuredPath)
    {
        if (!EncryptedVaultReplicaPath.TryResolve(configuredPath, out var replicaPath))
            throw new InvalidOperationException("PocketVault Web development vault identity configuration is invalid.");

        try
        {
            return new FileEncryptedVaultSnapshotReader(replicaPath)
                .ReadConfiguredSnapshotAsync()
                .GetAwaiter()
                .GetResult()
                .Header
                .VaultId;
        }
        catch (EncryptedVaultReplicaUnavailableException)
        {
            throw new InvalidOperationException("PocketVault Web development vault identity configuration is invalid.");
        }
    }
}
