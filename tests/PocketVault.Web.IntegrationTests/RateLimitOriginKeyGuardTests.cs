// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Todas as políticas de limite de pedidos usam <c>ClientOrigin.Key</c> (IPv6 agrupado por /64). Uma chave
/// crua de <c>RemoteIpAddress</c> deixa um cliente com um prefixo IPv6 rodar o balde a cada pedido e contornar o limite.
/// </summary>
public sealed class RateLimitOriginKeyGuardTests
{
    [Fact]
    public void Rate_limit_partitions_never_key_on_the_raw_remote_address()
    {
        var web = Path.Combine(FindRepositoryRoot(), "src", "PocketVault.Web");
        var offenders = Directory.EnumerateFiles(web, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("RemoteIpAddress?.ToString()", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) return directory.FullName;
        throw new InvalidOperationException("Repository root not found.");
    }
}
