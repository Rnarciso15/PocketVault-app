// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Hosting;

/// <summary>Política comum para detetar e impedir caminhos acidentais de execução E2E.</summary>
public static class E2EExecutionPolicy
{
    public const string MarkerEnvironmentVariable = "POCKETVAULT_E2E_EXECUTION";
    public const string RequiredMarkerValue = "1";

    public static bool IsE2EContext(string? mode, string? marker) =>
        marker is not null || string.Equals(mode, "E2E", StringComparison.Ordinal);

    public static bool IsE2EContext(IConfiguration configuration, string? marker) =>
        IsE2EContext(configuration[E2EDeploymentOptions.ModeKey], marker);

    /// <summary>
    /// Seleciona o modo E2E apenas quando os dois sinais independentes coincidem. Sem ambos, o caminho
    /// normal mantém-se; um sinal isolado ou inválido interrompe o arranque.
    /// </summary>
    public static bool ValidateMode(string? mode, string? marker)
    {
        if (marker is null &&
            (mode is null || string.Equals(mode, "Production", StringComparison.Ordinal)
                || string.Equals(mode, "Academic", StringComparison.Ordinal)))
            return false;

        if (!string.Equals(mode, "E2E", StringComparison.Ordinal) ||
            !string.Equals(marker, RequiredMarkerValue, StringComparison.Ordinal))
            throw new InvalidOperationException("The E2E execution markers are incomplete or inconsistent.");

        return true;
    }

}
