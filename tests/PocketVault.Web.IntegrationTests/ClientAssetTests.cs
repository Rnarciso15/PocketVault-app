// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Web.Components;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// The browser code is built by Vite into content-hashed files. These pin the three things that
/// matter about it: the page loads the built entries, the sources are no longer served as they are,
/// and nothing from the manifest reaches a script tag unless it is a plain hashed asset.
/// </summary>
public sealed class ClientAssetTests
{
    [Fact]
    public void Production_rejects_a_complete_customer_manifest_without_the_administrative_entry()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            var manifest = Path.Combine(root.FullName, "dist", ".vite", "manifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            File.WriteAllText(manifest, """{ "entries/vault.js": { "file": "assets/vault-VAULT001.js", "isEntry": true } }""");
            WriteBuiltFile(root.FullName, "assets/vault-VAULT001.js");
            Assert.Throws<InvalidOperationException>(() => new ClientAssetManifest(
                new TestEnvironment(root.FullName, Environments.Production), NullLogger<ClientAssetManifest>.Instance));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Administrative_entries_are_separate_from_customer_entries()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            var manifest = Path.Combine(root.FullName, "dist", ".vite", "manifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            File.WriteAllText(manifest, """
                { "entries/admin.js": { "file": "assets/admin-ADMIN001.js", "isEntry": true },
                  "entries/vault.js": { "file": "assets/vault-VAULT001.js", "isEntry": true } }
                """);
            var assets = new ClientAssetManifest(new TestEnvironment(root.FullName), NullLogger<ClientAssetManifest>.Instance);
            Assert.Equal(["/dist/assets/admin-ADMIN001.js"], assets.AdminEntryScripts);
            Assert.Equal(["/dist/assets/vault-VAULT001.js"], assets.EntryScripts);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task The_Vault_Page_Loads_The_Built_Hashed_Entries_And_Not_The_Sources()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            IsolatedWebTestHost.Configure(builder);
        });
        using var client = factory.CreateClient();
        var page = await client.GetStringAsync("/vault");

        Assert.Matches("<script type=\"module\" src=\"/dist/assets/vault-[A-Za-z0-9_-]{8}\\.js\"", page);
        Assert.Matches("<script type=\"module\" src=\"/dist/assets/account-[A-Za-z0-9_-]{8}\\.js\"", page);
        Assert.DoesNotContain("/security/vault-page.js", page);

        using var source = await client.GetAsync("/security/vault-page.js");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, source.StatusCode);

        // The Argon2id binaries are still served from where the loader fetches them.
        using var wasm = await client.GetAsync("/security/argon2id/dist/simd.wasm");
        Assert.Equal(System.Net.HttpStatusCode.OK, wasm.StatusCode);
    }

    [Fact]
    public async Task The_Vault_Page_Loads_No_Checkout_Entry_Or_Payment_Provider()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            IsolatedWebTestHost.Configure(builder));
        using var client = factory.CreateClient();

        var vault = await client.GetStringAsync("/vault");
        Assert.DoesNotContain("/dist/assets/checkout-", vault);
        Assert.DoesNotContain("stripe", vault, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("assets/vault-PwTVEMDA.js", true)]
    [InlineData("assets/account-session-BVR9vksE.js", true)]
    [InlineData("../appsettings.json", false)]
    [InlineData("assets/../../secret.js", false)]
    [InlineData("https://cdn.example.test/vault.js", false)]
    [InlineData("assets/vault.js", false)]
    [InlineData("assets/vault-PwTVEMDA.js?x=1", false)]
    public void Only_A_Plain_Hashed_Asset_Reaches_A_Script_Tag(string file, bool accepted)
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "dist", ".vite"));
            File.WriteAllText(Path.Combine(root.FullName, "dist", ".vite", "manifest.json"),
                $$"""{ "entries/vault.js": { "file": "{{file}}", "isEntry": true } }""");
            var environment = new TestEnvironment(root.FullName);

            if (accepted)
                Assert.Equal(["/dist/" + file], new ClientAssetManifest(environment, NullLogger<ClientAssetManifest>.Instance).EntryScripts);
            else
                Assert.Throws<InvalidOperationException>(() => new ClientAssetManifest(environment, NullLogger<ClientAssetManifest>.Instance));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Production_Refuses_To_Start_Without_A_Built_Client()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            Assert.Throws<InvalidOperationException>(() => new ClientAssetManifest(new TestEnvironment(root.FullName, Environments.Production), NullLogger<ClientAssetManifest>.Instance));
            Assert.Empty(new ClientAssetManifest(new TestEnvironment(root.FullName), NullLogger<ClientAssetManifest>.Instance).EntryScripts);
        }
        finally { root.Delete(recursive: true); }
    }

    /// <summary>
    /// npm run watch rebuilds under a running host. With the names cached from start-up the page kept
    /// asking for the previous build and stopped initialising, so outside Production a changed
    /// manifest is read again. Production reads it once.
    /// </summary>
    [Theory]
    [InlineData("Development", "/dist/assets/vault-SECOND01.js")]
    [InlineData("Production", "/dist/assets/vault-FIRST001.js")]
    public void A_Rebuilt_Manifest_Is_Picked_Up_Outside_Production(string environmentName, string expected)
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            var manifest = Path.Combine(root.FullName, "dist", ".vite", "manifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            File.WriteAllText(manifest, """{ "entries/vault.js": { "file": "assets/vault-FIRST001.js", "isEntry": true }, "entries/admin.js": { "file": "assets/admin-ADMIN001.js", "isEntry": true } }""");
            WriteBuiltFile(root.FullName, "assets/vault-FIRST001.js");
            WriteBuiltFile(root.FullName, "assets/admin-ADMIN001.js");
            var assets = new ClientAssetManifest(new TestEnvironment(root.FullName, environmentName), NullLogger<ClientAssetManifest>.Instance);
            Assert.Equal(["/dist/assets/vault-FIRST001.js"], assets.EntryScripts);

            File.WriteAllText(manifest, """{ "entries/vault.js": { "file": "assets/vault-SECOND01.js", "isEntry": true } }""");
            File.SetLastWriteTimeUtc(manifest, DateTime.UtcNow.AddMinutes(1));

            Assert.Equal([expected], assets.EntryScripts);
        }
        finally { root.Delete(recursive: true); }
    }

    private static void WriteBuiltFile(string webRoot, string relative)
    {
        var path = Path.Combine(webRoot, "dist", relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "// built");
    }

    /// <summary>
    /// The manifest sits in a hidden folder that copy and restore tools skip, so a half-applied deployment can pair
    /// one version's manifest with another version's files. The page then asks for scripts that answer 404 and stays
    /// on "A verificar a sessão…". Production refuses to start instead, so the outage is visible and explained.
    /// </summary>
    [Fact]
    public void Production_Refuses_To_Start_When_The_Manifest_Names_A_File_That_Is_Not_On_Disk()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            var manifest = Path.Combine(root.FullName, "dist", ".vite", "manifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            File.WriteAllText(manifest, """
                { "entries/vault.js": { "file": "assets/vault-NEWBUILD.js", "isEntry": true, "css": ["assets/vault-NEWBUILD.css"] } }
                """);
            WriteBuiltFile(root.FullName, "assets/vault-OLDBUILD.js");   // the other version's files

            var refused = Assert.Throws<InvalidOperationException>(() =>
                new ClientAssetManifest(new TestEnvironment(root.FullName, Environments.Production), NullLogger<ClientAssetManifest>.Instance));
            Assert.Contains("incomplete", refused.Message);

            // Everywhere else the page still renders, with a warning, so a half-built dev tree stays workable.
            var development = new ClientAssetManifest(new TestEnvironment(root.FullName), NullLogger<ClientAssetManifest>.Instance);
            Assert.Equal(["/dist/assets/vault-NEWBUILD.js"], development.EntryScripts);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Production_Starts_When_Every_Built_File_The_Manifest_Names_Is_There()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            var manifest = Path.Combine(root.FullName, "dist", ".vite", "manifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            File.WriteAllText(manifest, """
                { "entries/admin.js": { "file": "assets/admin-ADMIN001.js", "isEntry": true },
                  "entries/vault.js": { "file": "assets/vault-NEWBUILD.js", "isEntry": true, "css": ["assets/vault-NEWBUILD.css"] },
                  "_shared.js": { "file": "assets/shared-NEWBUILD.js" } }
                """);
            WriteBuiltFile(root.FullName, "assets/vault-NEWBUILD.js");
            WriteBuiltFile(root.FullName, "assets/vault-NEWBUILD.css");
            WriteBuiltFile(root.FullName, "assets/shared-NEWBUILD.js");
            WriteBuiltFile(root.FullName, "assets/admin-ADMIN001.js");

            var assets = new ClientAssetManifest(new TestEnvironment(root.FullName, Environments.Production), NullLogger<ClientAssetManifest>.Instance);

            Assert.Equal(["/dist/assets/vault-NEWBUILD.js"], assets.EntryScripts);
            Assert.Equal(["/dist/assets/admin-ADMIN001.js"], assets.AdminEntryScripts);
        }
        finally { root.Delete(recursive: true); }
    }

    /// <summary>
    /// The check above must never reject what our own build produces, or the published site would refuse to start.
    /// </summary>
    [Fact]
    public void The_Client_Vite_Builds_Passes_The_Production_Completeness_Check()
    {
        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!File.Exists(Path.Combine(webRoot, "dist", ".vite", "manifest.json")))
            webRoot = Path.Combine(FindRepositoryRoot(), "src", "PocketVault.Web", "wwwroot");

        var assets = new ClientAssetManifest(new TestEnvironment(webRoot, Environments.Production), NullLogger<ClientAssetManifest>.Instance);

        Assert.NotEmpty(assets.EntryScripts);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    /// <summary>A manifest caught halfway through being written keeps the previous build in use.</summary>
    [Fact]
    public void A_Partly_Written_Manifest_Keeps_The_Previous_Build()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-manifest-");
        try
        {
            var manifest = Path.Combine(root.FullName, "dist", ".vite", "manifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            File.WriteAllText(manifest, """{ "entries/vault.js": { "file": "assets/vault-FIRST001.js", "isEntry": true } }""");
            var assets = new ClientAssetManifest(new TestEnvironment(root.FullName), NullLogger<ClientAssetManifest>.Instance);

            File.WriteAllText(manifest, """{ "entries/vault.js": { "fi""");
            File.SetLastWriteTimeUtc(manifest, DateTime.UtcNow.AddMinutes(1));

            Assert.Equal(["/dist/assets/vault-FIRST001.js"], assets.EntryScripts);
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class TestEnvironment(string webRoot, string name = "Development") : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = webRoot;
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
        public string ApplicationName { get; set; } = "PocketVault.Web";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = webRoot;
        public string EnvironmentName { get; set; } = name;
    }
}
