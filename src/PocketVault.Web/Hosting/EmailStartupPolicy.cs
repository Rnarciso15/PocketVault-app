// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Billing;
using PocketVault.Web.Infrastructure.Email;

namespace PocketVault.Web.Hosting;

/// <summary>
/// Email transacional fail-closed. Em Production, com a entrega ligada ou com o registo público pedido expressamente,
/// uma configuração SMTP em falta ou inválida impede o arranque: nunca há um transporte fictício nem um «envio» que
/// só acumula na fila enquanto as contas dependem da confirmação por email. A mensagem nomeia as OPÇÕES, nunca valores.
/// </summary>
internal static class EmailStartupPolicy
{
    public static void EnsureConfigured(IConfiguration configuration, IHostEnvironment environment)
    {
        var options = configuration.GetSection(MonsterAspSmtpOptions.SectionName).Get<MonsterAspSmtpOptions>() ?? new MonsterAspSmtpOptions();
        var production = environment.IsProduction();
        var registrationRequested = AcademicRegistrationSetting.IsExplicitlyEnabled(configuration);
        if (!(production || options.DeliveryEnabled || registrationRequested)) return;

        var invalid = options.Validate();
        if (invalid.Count != 0)
            throw new InvalidOperationException("PocketVault Web email configuration is missing or invalid: "
                + string.Join(", ", invalid.Select(name => "PocketVault__Email__" + name)) + ".");

        // Em Production o registo público (fechado por omissão; só abre com SQL e PublicRegistrationEnabled=true explícito) precisa da entrega real: sem ela
        // a conta nova nunca recebe a ligação de confirmação. Mantém-se o registo fechado (…PublicRegistrationEnabled=false ou ausente)
        // ou liga-se a entrega depois do teste (runbook de email).
        if (production && !options.DeliveryEnabled && AcademicRegistrationSetting.IsEnabled(configuration, environment))
            throw new InvalidOperationException(
                "PocketVault Web public registration requires PocketVault__Email__DeliveryEnabled=true "
                + "(or PocketVault__Academic__PublicRegistrationEnabled=false).");
    }
}
