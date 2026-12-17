// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// O movimento usa a API nativa do browser e permanece fora dos módulos de segurança.
/// A página continua a receber JavaScript servido: a redução de dependências não elimina o limite da ADR-0025.
/// </summary>
public sealed partial class MotionBoundaryTests
{
    private static readonly string WebRoot = Path.Combine(FindRepository(), "src", "PocketVault.Web");

    [Fact]
    public void No_Security_Module_Loads_Animation_Code()
    {
        var security = Path.Combine(WebRoot, "Client", "security");
        var offenders = Directory.EnumerateFiles(security, "*.js", SearchOption.AllDirectories)
            .Where(file => ImportsMotion().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(WebRoot, file))
            .ToArray();

        Assert.True(offenders.Length == 0, "Security modules must not import GSAP or motion.js: " + string.Join(", ", offenders));
    }

    [Fact]
    public void No_Client_Module_Imports_Gsap()
    {
        var importers = Directory.EnumerateFiles(Path.Combine(WebRoot, "Client"), "*.js", SearchOption.AllDirectories)
            .Where(file => ImportsGsap().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(Path.Combine(WebRoot, "Client"), file).Replace('\\', '/'))
            .ToArray();

        Assert.Empty(importers);
    }

    /// <summary>It animates elements; it has no business reading what is in them.</summary>
    [Fact]
    public void The_Motion_Layer_Reads_Nothing_From_The_Page()
    {
        var source = File.ReadAllText(Path.Combine(WebRoot, "Client", "ui", "motion.js"));
        foreach (var reading in new[] { ".value", "textContent", "innerText", "innerHTML", "getAttribute", "dataset", "fetch(", "localStorage", "sessionStorage", "indexedDB" })
            Assert.DoesNotContain(reading, source);
    }

    [Fact]
    public void The_Built_Bundle_Does_Not_Include_The_Removed_Animation_Runtime()
    {
        var assets = Path.Combine(WebRoot, "wwwroot", "dist", "assets");
        var vault = Directory.EnumerateFiles(assets, "vault-*.js").Single();
        var bundle = File.ReadAllText(vault);
        Assert.DoesNotContain("GreenSock", bundle);
        Assert.DoesNotContain("https://gsap.com/standard-license", bundle);
        Assert.DoesNotContain("\"gsap\"", File.ReadAllText(Path.Combine(WebRoot, "package.json")));
    }

    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) return directory.FullName;
        throw new InvalidOperationException("The repository root was not found.");
    }

    [GeneratedRegex("""(from|import)\s*\(?\s*["'](gsap[^"']*|[^"']*/ui/motion\.js)["']""")]
    private static partial Regex ImportsMotion();

    [GeneratedRegex("""(from|import)\s*\(?\s*["']gsap[^"']*["']""")]
    private static partial Regex ImportsGsap();

}
