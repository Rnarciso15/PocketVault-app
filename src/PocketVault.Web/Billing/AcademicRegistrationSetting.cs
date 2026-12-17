// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Billing;

/// <summary>
/// Decide se o registo público está aberto. Fechado por omissão (a abertura é uma decisão do proprietário):
/// <c>PocketVault:Academic:PublicRegistrationEnabled=true</c> abre-o e exige SQL configurado, senão o arranque falha.
/// O primeiro administrador nunca nasce daqui.
/// </summary>
internal static class AcademicRegistrationSetting
{
    public const string Key = "PocketVault:Academic:PublicRegistrationEnabled";

    public static bool PrerequisitesPresent(IConfiguration configuration, IHostEnvironment environment) =>
        !string.IsNullOrWhiteSpace(configuration.GetConnectionString("PocketVaultAuth"));

    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment) =>
        IsExplicitlyEnabled(configuration) && PrerequisitesPresent(configuration, environment);

    public static bool IsExplicitlyEnabled(IConfiguration configuration) =>
        bool.TryParse(configuration[Key], out var explicitValue) && explicitValue;
}