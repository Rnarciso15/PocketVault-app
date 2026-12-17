// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;
using System.Text.Json;

namespace PocketVault.Web.IntegrationTests;

public sealed class PasskeyRpConfigurationTests
{
    [Theory]
    [InlineData("http", "http://localhost:5276")]
    [InlineData("https", "https://localhost:7083")]
    public void Development_launch_profiles_configure_a_matching_local_passkey_origin(string profile, string origin)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "PocketVault.slnx")))
            root = root.Parent;
        Assert.NotNull(root);

        using var launchSettings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root!.FullName, "src", "PocketVault.Web", "Properties", "launchSettings.json")));
        var variables = launchSettings.RootElement.GetProperty("profiles").GetProperty(profile)
            .GetProperty("environmentVariables");
        var rpId = variables.GetProperty("PocketVault__WebAuthn__RpId").GetString();
        var configuredOrigin = variables.GetProperty("PocketVault__WebAuthn__AllowedOrigin").GetString();
        Assert.Equal("localhost", rpId);
        Assert.Equal(origin, configuredOrigin);
        Assert.True(new PasskeyRpConfiguration(rpId, configuredOrigin).IsValid);
    }

    [Fact]
    public void Development_defaults_vault_replica_to_the_store_used_for_initialization()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "PocketVault.slnx")))
            root = root.Parent;
        Assert.NotNull(root);

        using var settings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root!.FullName, "src", "PocketVault.Web", "appsettings.Development.json")));

        Assert.Equal("Store", settings.RootElement.GetProperty("Vault").GetProperty("ReplicaSource").GetString());
    }

    [Fact]
    public void Development_uses_https_as_the_default_launch_profile()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "PocketVault.slnx")))
            root = root.Parent;
        Assert.NotNull(root);

        using var launchSettings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root!.FullName, "src", "PocketVault.Web", "Properties", "launchSettings.json")));
        var profiles = launchSettings.RootElement.GetProperty("profiles");
        var firstProfile = profiles.EnumerateObject().First();

        Assert.Equal("https", firstProfile.Name);
        Assert.StartsWith("https://", firstProfile.Value.GetProperty("applicationUrl").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pocketvault.pt", "https://www.pocketvault.pt", true)]
    [InlineData("pocketvault.runasp.net", "https://www.pocketvault.pt", false)]
    [InlineData("example.test", "https://example.test", true)]
    [InlineData("example.test", "https://vault.example.test", true)]
    [InlineData("localhost", "http://localhost:5276", true)]
    [InlineData("example.test", "https://example.test.attacker.invalid", false)]
    [InlineData("example.test", "http://example.test", false)]
    [InlineData("127.0.0.1", "https://127.0.0.1", false)]
    [InlineData("example.test", "https://example.test/extra", false)]
    public void RP_domain_and_origin_are_explicit_and_bound(string rpId, string origin, bool expected)
    {
        Assert.Equal(expected, new PasskeyRpConfiguration(rpId, origin).IsValid);
    }
}
