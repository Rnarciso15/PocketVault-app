// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using PocketVault.Application.Updates;

namespace PocketVault.UnitTests;

public sealed class SemanticVersionPathologicalInputTests
{
    [Fact]
    public void Long_hostile_version_strings_are_refused_quickly()
    {
        var clock = Stopwatch.StartNew();
        foreach (var value in new[] { "1.2.3-" + new string('a', 200_000), "1.2.3-" + string.Join('.', Enumerable.Repeat("a-", 50_000)), "1.2.3+" + new string('-', 200_000), new string('9', 100_000) + ".0.0" })
            _ = SemanticVersion.TryParse(value, out _);   // o resultado não importa: tem de terminar depressa e sem exceção
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Demorou {clock.Elapsed}.");
        Assert.True(SemanticVersion.TryParse("1.2.3-rc.1+build.5", out var version));
        Assert.True(version.IsPrerelease);
    }
}
