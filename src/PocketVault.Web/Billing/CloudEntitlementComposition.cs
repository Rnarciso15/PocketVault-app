// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Quotas;

namespace PocketVault.Web.Billing;

/// <summary>Fonte do direito Cloud: gratuita para contas autenticadas com email confirmado, limitada só pelas quotas técnicas (ADR-0097, revisto em 2026-12-02).</summary>
internal static class CloudEntitlementComposition
{
    public static bool UsesAccountRights(IConfiguration configuration, IHostEnvironment environment) =>
        AcademicRegistrationSetting.PrerequisitesPresent(configuration, environment);

    /// <summary>
    /// 2026-12-02: o Cloud é gratuito. A fonte já não depende de Stripe nem de subscrições; só as quotas técnicas
    /// (<c>PocketVault:Quotas</c>) limitam o uso. Autenticação, email confirmado e isolamento por cofre continuam a
    /// decidir antes desta fonte em <see cref="PocketVault.Web.Auth.CloudAccessAuthorization"/>.
    /// </summary>
    public static IServiceCollection AddCloudEntitlementSource(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var quotas = new CloudTechnicalQuotas();
        configuration.GetSection(CloudTechnicalQuotas.ConfigurationSection).Bind(quotas);
        services.AddSingleton(quotas.Validate());
        return services.AddSingleton<ICloudEntitlementSource, FreeCloudEntitlementSource>();
    }
}
