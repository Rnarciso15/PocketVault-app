// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// The Web takes its colours from the unified design system (design-system/tokens/colors.json, the one the landing is
/// built on), through wwwroot/tokens.css. These keep it that way.
/// </summary>
public sealed partial class DesignTokenTests
{
    private static readonly string WebRoot = Path.Combine(FindRepository(), "src", "PocketVault.Web");

    private static IEnumerable<string> Stylesheets() =>
        Directory.EnumerateFiles(Path.Combine(WebRoot, "Components"), "*.css", SearchOption.AllDirectories)
            .Append(Path.Combine(WebRoot, "wwwroot", "app.css"))
            .Concat(Directory.Exists(Path.Combine(WebRoot, "wwwroot", "css"))
                ? Directory.EnumerateFiles(Path.Combine(WebRoot, "wwwroot", "css"), "*.css", SearchOption.AllDirectories)
                : []);

    [Fact]
    public void No_Stylesheet_Writes_A_Colour_Outside_The_Tokens()
    {
        var offenders = Stylesheets()
            .SelectMany(file => ColourLiteral().Matches(StripComments(File.ReadAllText(file)))
                .Select(match => $"{Path.GetRelativePath(WebRoot, file)}: {match.Value}"))
            .ToArray();

        Assert.True(offenders.Length == 0,
            "Colours belong in wwwroot/tokens.css; use a var(--token):" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>A misspelt token is not an error in a browser, just a missing colour.</summary>
    [Fact]
    public void Every_Token_Used_Is_Defined()
    {
        var webTokens = Path.Combine(WebRoot, "wwwroot", "tokens.css");
        var officialTokens = Path.Combine(FindRepository(), "design-system", "generated", "tokens.css");
        var defined = Declaration().Matches(File.ReadAllText(webTokens) + File.ReadAllText(officialTokens))
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var undefined = Stylesheets().Append(webTokens)
            .SelectMany(file => Usage().Matches(File.ReadAllText(file))
                .Select(match => match.Groups[1].Value)
                .Where(name => !defined.Contains(name))
                .Select(name => $"{Path.GetRelativePath(WebRoot, file)}: --{name}"))
            .Distinct()
            .ToArray();

        Assert.True(undefined.Length == 0, "Used but not defined in tokens.css:" + Environment.NewLine + string.Join(Environment.NewLine, undefined));
        Assert.Contains("bg-app", defined);
        Assert.Contains("accent-fill", defined);
    }

    /// <summary>The design system's values, not approximations of them: this is what "the same product" means. The Desktop palette is aligned in its own step.</summary>
    [Theory]
    [InlineData("bg-app", "#141518")]
    [InlineData("surface-1", "#1D1E22")]
    [InlineData("text-primary", "#F2F5FA")]
    [InlineData("text-secondary", "#C4C6CC")]
    [InlineData("accent-text", "#9BCAFF")]
    [InlineData("accent-fill", "#1768C9")]
    [InlineData("focus-ring", "#9BCAFF")]
    [InlineData("danger-fill", "#B3263A")]
    public void Tokens_Carry_The_Design_System_Values(string token, string value)
    {
        var tokens = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "tokens.css"));
        Assert.Equal(value, Hex(tokens, token), ignoreCase: true);
    }

    /// <summary>
    /// A service avatar is a hue on a tile of the same hue mixed into the surface. The hue has to be legible on the
    /// surface it sits on, so the eight are measured (WCAG relative luminance) rather than trusted to the eye.
    /// </summary>
    [Theory]
    [InlineData("hue-1")] [InlineData("hue-2")] [InlineData("hue-3")] [InlineData("hue-4")]
    [InlineData("hue-5")] [InlineData("hue-6")] [InlineData("hue-7")] [InlineData("hue-8")]
    [InlineData("text-secondary")] [InlineData("text-tertiary")] [InlineData("accent-text")]
    public void Foreground_Tokens_Read_At_Least_4_5_To_1_On_The_Tile_Surface(string token)
    {
        var tokens = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "tokens.css"));
        var ratio = Contrast(Hex(tokens, token), Hex(tokens, "surface-1"));
        Assert.True(ratio >= 4.5, $"--{token} on --surface-1 is {ratio:0.00}:1, below 4.5:1");
    }

    [Theory]
    [InlineData("text-secondary")] [InlineData("text-tertiary")] [InlineData("accent-text")]
    public void Light_Admin_Foreground_Tokens_Read_At_Least_4_5_To_1(string token)
    {
        var rule = LightAdminRule(File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "tokens.css")));
        var ratio = Contrast(ScopedHex(rule, token), ScopedHex(rule, "surface-1"));
        Assert.True(ratio >= 4.5, $"administração clara: --{token} sobre --surface-1 tem {ratio:0.00}:1, abaixo de 4,5:1");
    }

    [Fact]
    public void Vault_Has_No_Light_Theme_But_Admin_Keeps_Its_Own()
    {
        var css = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "tokens.css"));
        Assert.DoesNotContain(".pv-page[data-vault-theme=\"light\"]", css, StringComparison.Ordinal);
        Assert.NotEmpty(LightAdminRule(css));
    }

    [Theory]
    [InlineData("accent-fill")] [InlineData("accent-hover")]
    public void Dark_Theme_Primary_Button_Has_4_5_To_1_Text_Contrast(string token)
    {
        var tokens = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "tokens.css"));
        Assert.True(Contrast(Hex(tokens, "on-accent"), Hex(tokens, token)) >= 4.5,
            $"tema escuro: texto do botão sobre --{token} fica abaixo de 4,5:1");
    }

    [Fact]
    public void Dark_Theme_Administrative_Primary_Button_Has_4_5_To_1_Text_Contrast()
    {
        var tokens = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "tokens.css"));
        Assert.True(Contrast(Hex(tokens, "on-accent-pressed"), Hex(tokens, "accent-pressed")) >= 4.5,
            "tema escuro: texto do botão administrativo sobre --accent-pressed fica abaixo de 4,5:1");
    }

    private static string LightAdminRule(string css)
    {
        var match = Regex.Match(css, @"(?s)\.admin-app\[data-theme=""light""\]\s*\{([^}]*)\}");
        Assert.True(match.Success, "A regra de tokens claros da administração está ausente.");
        return match.Groups[1].Value;
    }

    private static string ScopedHex(string rule, string token)
    {
        var match = Regex.Match(rule, $@"--{Regex.Escape(token)}:\s*(#[0-9A-Fa-f]{{6}})\s*;");
        if (!match.Success && token == "on-accent") return "#FFFFFF";
        Assert.True(match.Success, $"--{token} não está definido na regra de tema claro.");
        return match.Groups[1].Value;
    }

    [Fact]
    public void There_Are_Eight_Distinct_Avatar_Hues()
    {
        var tokens = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "tokens.css"));
        var hues = Enumerable.Range(1, 8).Select(n => Hex(tokens, $"hue-{n}")).ToArray();
        Assert.Equal(8, hues.Distinct().Count());
    }

    private static string Hex(string css, string token)
    {
        var match = Regex.Match(css, $@"--{Regex.Escape(token)}:\s*(?:(#[0-9A-Fa-f]{{6}})|var\(--(pv-[a-z0-9-]+)\))\s*;");
        Assert.True(match.Success, $"--{token} não é uma cor hexadecimal nem um alias oficial.");
        if (match.Groups[1].Success) return match.Groups[1].Value;
        var official = File.ReadAllText(Path.Combine(FindRepository(), "design-system", "generated", "tokens.css"));
        var resolved = Regex.Match(official, $@"--{Regex.Escape(match.Groups[2].Value)}:\s*(#[0-9A-Fa-f]{{6}})\s*;");
        Assert.True(resolved.Success, $"O alias --{match.Groups[2].Value} não resolve para uma cor oficial.");
        return resolved.Groups[1].Value;
    }

    private static double Luminance(string hex)
    {
        static double Channel(int value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(Convert.ToInt32(hex.Substring(1, 2), 16)) + 0.7152 * Channel(Convert.ToInt32(hex.Substring(3, 2), 16)) + 0.0722 * Channel(Convert.ToInt32(hex.Substring(5, 2), 16));
    }

    private static double Contrast(string foreground, string background)
    {
        var (light, dark) = (Luminance(foreground), Luminance(background));
        if (light < dark) (light, dark) = (dark, light);
        return (light + 0.05) / (dark + 0.05);
    }

    private static string StripComments(string css) => Comment().Replace(css, "");

    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) return directory.FullName;
        throw new InvalidOperationException("The repository root was not found.");
    }

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(|\boklch\(")]
    private static partial Regex ColourLiteral();

    [GeneratedRegex(@"--([a-z0-9-]+)\s*:")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"var\(\s*--([a-z0-9-]+)")]
    private static partial Regex Usage();

    [GeneratedRegex(@"/\*[\s\S]*?\*/")]
    private static partial Regex Comment();
}
