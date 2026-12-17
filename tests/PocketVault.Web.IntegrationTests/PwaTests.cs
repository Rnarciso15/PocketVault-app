// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// The Web as an installable app on a phone. What is pinned: the manifest says what the icons really
/// are, the colours are the design system's, the page links all of it, the worker exists and is served
/// where it can control the whole site, and the offline page is a static file that carries nothing.
/// </summary>
public sealed partial class PwaTests
{
    private static readonly string WebRoot = Path.Combine(FindRepository(), "src", "PocketVault.Web");
    private static readonly string PublicRoot = Path.Combine(WebRoot, "wwwroot");

    private static JsonElement Manifest() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(PublicRoot, "manifest.webmanifest"))).RootElement;

    [Fact]
    public void The_Manifest_Describes_A_Standalone_App_That_Opens_On_The_Vault()
    {
        var manifest = Manifest();
        Assert.Equal("standalone", manifest.GetProperty("display").GetString());
        Assert.Equal("/vault", manifest.GetProperty("start_url").GetString());
        Assert.Equal("/", manifest.GetProperty("scope").GetString());
        Assert.StartsWith(manifest.GetProperty("scope").GetString()!.TrimEnd('/'), manifest.GetProperty("start_url").GetString());
        Assert.Equal("/vault", manifest.GetProperty("id").GetString());
        Assert.False(string.IsNullOrWhiteSpace(manifest.GetProperty("name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(manifest.GetProperty("short_name").GetString()));
    }

    [Fact]
    public void The_Manifest_And_The_Page_Use_The_Design_Systems_Background()
    {
        var tokens = File.ReadAllText(Path.Combine(PublicRoot, "tokens.css"));
        Assert.Contains("--bg-app: var(--pv-color-surface-app-base);", tokens);
        var generatedTokens = File.ReadAllText(Path.Combine(FindRepository(), "design-system", "generated", "tokens.css"));
        var background = TokenValue.Match(generatedTokens, "pv-color-surface-app-base");
        var manifest = Manifest();

        Assert.Equal(background, manifest.GetProperty("background_color").GetString(), ignoreCase: true);
        Assert.Equal(background, manifest.GetProperty("theme_color").GetString(), ignoreCase: true);
        Assert.Contains($"name=\"theme-color\" content=\"{background}\"", File.ReadAllText(Path.Combine(WebRoot, "Components", "App.razor")), StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"name=\"theme-color\" content=\"{background}\"", File.ReadAllText(Path.Combine(PublicRoot, "offline.html")), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Every_Icon_Exists_Is_A_Png_Of_The_Size_The_Manifest_Declares_And_Is_Opaque()
    {
        var icons = Manifest().GetProperty("icons").EnumerateArray().ToArray();
        Assert.Contains(icons, icon => icon.GetProperty("sizes").GetString() == "192x192");
        Assert.Contains(icons, icon => icon.GetProperty("sizes").GetString() == "512x512" && icon.GetProperty("purpose").GetString() == "any");
        Assert.Contains(icons, icon => icon.GetProperty("purpose").GetString() == "maskable");

        foreach (var icon in icons)
        {
            var path = Path.Combine(PublicRoot, icon.GetProperty("src").GetString()!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), $"{icon.GetProperty("src")} is missing");
            Assert.Equal("image/png", icon.GetProperty("type").GetString());
            var (width, height, colourType) = Png(path);
            Assert.Equal(icon.GetProperty("sizes").GetString(), $"{width}x{height}");
            // iOS fills transparency with black and Android may mask an icon: neither is what a lock should look like.
            Assert.Equal(2, colourType); // truecolour, no alpha channel
        }

        var (appleWidth, appleHeight, appleColour) = Png(Path.Combine(PublicRoot, "icons", "apple-touch-icon-180.png"));
        Assert.Equal((180, 180, 2), (appleWidth, appleHeight, appleColour));
    }

    [Fact]
    public async Task The_Vault_Page_Links_The_Manifest_The_Icon_And_The_Installed_App_Metadata()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = await client.GetStringAsync("/login");

        Assert.Contains("rel=\"manifest\" href=\"/manifest.webmanifest\"", html);
        Assert.Contains("rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"/icons/apple-touch-icon-180.png\"", html);
        Assert.Contains("viewport-fit=cover", html);
        Assert.Contains("name=\"apple-mobile-web-app-capable\" content=\"yes\"", html);
        Assert.Contains("name=\"apple-mobile-web-app-status-bar-style\"", html);
        Assert.Contains("name=\"apple-mobile-web-app-title\" content=\"PocketVault\"", html);
    }

    [Theory]
    [InlineData("/manifest.webmanifest", "application/manifest+json")]
    [InlineData("/sw.js", "text/javascript")]
    [InlineData("/offline.html", "text/html")]
    [InlineData("/icons/icon-192.png", "image/png")]
    [InlineData("/icons/icon-512.png", "image/png")]
    [InlineData("/icons/icon-maskable-512.png", "image/png")]
    [InlineData("/icons/apple-touch-icon-180.png", "image/png")]
    [InlineData("/tokens.css", "text/css")]
    [InlineData("/app.css", "text/css")]
    public async Task The_Installed_App_Files_Are_Served_From_The_Site_Root_With_The_Right_Type(string path, string contentType)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith(contentType, response.Content.Headers.ContentType!.MediaType!.Length == 0 ? "" : response.Content.Headers.ContentType.MediaType!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_Offline_Page_Is_Static_And_Carries_Nothing_Of_The_Vault()
    {
        var page = File.ReadAllText(Path.Combine(PublicRoot, "offline.html"));
        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style=", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/api/", page, StringComparison.OrdinalIgnoreCase);
        // Everything it loads it shares with the site, and it says plainly that it holds no vault.
        Assert.Contains("href=\"/design-tokens.css\"", page);
        Assert.Contains("href=\"/tokens.css\"", page);
        Assert.Contains("href=\"/app.css\"", page);
        Assert.Contains("Nada do teu cofre", page);
    }

    [Fact]
    public void Only_The_Offline_Page_Is_Ever_Cached_And_Only_At_Install()
    {
        var worker = File.ReadAllText(Path.Combine(PublicRoot, "sw.js"));
        // The list installed is the page and the three stylesheets it uses, and nothing else is written.
        Assert.Equal(1, Regex.Count(worker, @"cache\.addAll\("));
        Assert.DoesNotContain(".put(", worker);
        Assert.DoesNotContain("cache.add(", worker);
        Assert.DoesNotContain("indexedDB", worker);
        Assert.DoesNotContain("localStorage", worker);
        Assert.DoesNotContain("importScripts", worker);
        Assert.Matches(@"const SHELL = \[OFFLINE, ""/design-tokens.css"", ""/tokens.css"", ""/app.css""\];", worker);
    }

    [Fact]
    public void Administrative_paths_bypass_the_vault_offline_fallback()
    {
        var worker = File.ReadAllText(Path.Combine(PublicRoot, "sw.js"));
        var exclusion = worker.IndexOf("url.pathname === \"/admin\"", StringComparison.Ordinal);
        var navigation = worker.IndexOf("request.mode === \"navigate\"", StringComparison.Ordinal);
        Assert.True(exclusion >= 0 && navigation > exclusion);
        Assert.Contains("url.pathname.startsWith(\"/admin/\")", worker);
        Assert.Contains("url.pathname === \"/api/admin\"", worker);
        Assert.Contains("url.pathname.startsWith(\"/api/admin/\")", worker);
        var admin = File.ReadAllText(Path.Combine(WebRoot, "Client", "entries", "admin.js"));
        Assert.DoesNotContain("registerOfflinePage", admin);
    }

    [Fact]
    public void The_Worker_Is_Registered_From_Both_Entry_Points_Through_One_Module()
    {
        foreach (var entry in new[] { "vault.js", "account.js" })
        {
            var source = File.ReadAllText(Path.Combine(WebRoot, "Client", "entries", entry));
            Assert.Contains("registerOfflinePage", source);
            Assert.Contains("../ui/pwa.js", source);
        }
        Assert.DoesNotContain("registerOfflinePage", string.Join("\n", Directory
            .EnumerateFiles(Path.Combine(WebRoot, "Client", "security"), "*.js", SearchOption.AllDirectories)
            .Select(File.ReadAllText)));
    }

    private static (int Width, int Height, int ColourType) Png(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), $"{path} is not a PNG");
        return (BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)), bytes[25]);
    }

    private static string FindRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) return directory.FullName;
        throw new InvalidOperationException("The repository root was not found.");
    }

    private static class TokenValue
    {
        public static string Match(string css, string name)
        {
            var match = Regex.Match(css, $@"--{Regex.Escape(name)}:\s*(#[0-9A-Fa-f]{{6}})\s*;");
            Assert.True(match.Success, $"--{name} is not defined as a hex colour in tokens.css");
            return match.Groups[1].Value;
        }
    }
}
