// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Hosting;

public static class DesktopBetaDownloadEndpoints
{
    private const string BetaAsset = "https://github.com/Rnarciso15/PocketVault-Downloads/releases/download/v0.5.3-beta.1/PocketVaultSetup.exe";

    public static IEndpointRouteBuilder MapDesktopBetaDownload(this IEndpointRouteBuilder endpoints, IConfiguration configuration)
    {
        endpoints.MapGet("/downloads/PocketVaultSetup.exe", () =>
            configuration.GetValue<bool>("PocketVault:Distribution:DesktopBetaDownloadEnabled")
                ? Results.Redirect(BetaAsset)
                : Results.NotFound())
            .AllowAnonymous();
        return endpoints;
    }
}
