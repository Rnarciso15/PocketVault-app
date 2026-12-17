// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Hosting;

/// <summary>Configuração que só é aceite quando o operador seleciona explicitamente o deployment E2E.</summary>
public sealed record E2EDeploymentOptions(Uri PublicOrigin)
{
    public const string ModeKey = "PocketVault:Deployment:Mode";
    public const int KestrelPort = 5186;

    public static E2EDeploymentOptions? Load(IConfiguration configuration) =>
        Load(configuration, Environment.GetEnvironmentVariable(E2EExecutionPolicy.MarkerEnvironmentVariable));

    public static E2EDeploymentOptions? Load(IConfiguration configuration, string? executionMarker)
    {
        var mode = configuration[ModeKey];
        if (!E2EExecutionPolicy.ValidateMode(mode, executionMarker)) return null;

        var publicOriginText = configuration["PocketVault:E2E:PublicOrigin"];
        if (!Uri.TryCreate(publicOriginText, UriKind.Absolute, out var publicOrigin) ||
            publicOrigin.Scheme != Uri.UriSchemeHttps ||
            publicOrigin.UserInfo.Length != 0 ||
            publicOrigin.AbsolutePath != "/" ||
            publicOrigin.Query.Length != 0 ||
            publicOrigin.Fragment.Length != 0 ||
            publicOrigin.Port != 8443 ||
            publicOrigin.HostNameType != UriHostNameType.Dns ||
            publicOrigin.Host.Contains('*'))
            throw new InvalidOperationException("The E2E public origin is invalid.");

        var allowedHosts = (configuration["AllowedHosts"] ?? string.Empty)
            .Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (allowedHosts.Length != 1 || !string.Equals(allowedHosts[0], publicOrigin.Host, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("AllowedHosts must contain only the configured E2E public hostname.");

        if (!string.IsNullOrWhiteSpace(configuration["urls"]) ||
            !string.IsNullOrWhiteSpace(configuration["http_ports"]) ||
            !string.IsNullOrWhiteSpace(configuration["https_ports"]) ||
            configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
            throw new InvalidOperationException("E2E Kestrel endpoints are fixed to the approved loopback listener.");

        return new E2EDeploymentOptions(publicOrigin);
    }

    public static E2EDeploymentOptions? LoadForServer(IConfiguration configuration, string environmentName, string? executionMarker)
    {
        var options = Load(configuration, executionMarker);
        if (options is not null) ValidateServerRuntime(environmentName, configuration, executionMarker);
        return options;
    }

    public static void ValidateServerRuntime(string environmentName, IConfiguration configuration, string? executionMarker)
    {
        if (!E2EExecutionPolicy.ValidateMode(configuration[ModeKey], executionMarker))
            throw new InvalidOperationException("E2E server execution requires both execution markers.");

        if (!string.Equals(environmentName, Environments.Production, StringComparison.Ordinal))
            throw new InvalidOperationException("E2E server execution requires ASPNETCORE_ENVIRONMENT=Production.");

        if (!bool.TryParse(configuration[VaultWriteSwitch.WritesEnabledKey], out var configuredWrites) || configuredWrites)
            throw new InvalidOperationException("E2E server execution requires Vault:WritesEnabled=false explicitly.");

        var environment = new E2EHostEnvironment(environmentName);
        if (VaultWriteSwitch.IsOn(environment, configuration))
            throw new InvalidOperationException("The effective vault write switch must be off for E2E execution.");
    }

    private sealed class E2EHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "PocketVault.Web";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

}
