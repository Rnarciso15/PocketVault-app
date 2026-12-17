// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.HttpsPolicy;

namespace PocketVault.Web.Hosting;

/// <summary>
/// HSTS de 1 ano (2026-11-18). <c>preload</c> nunca é ativado automaticamente (a inclusão na lista é um compromisso difícil
/// de desfazer). <c>includeSubDomains</c> fica desligado por omissão: só o proprietário o liga
/// (<c>PocketVault:Hsts:IncludeSubDomains=true</c>) depois de confirmar que TODOS os subdomínios do domínio servem HTTPS.
/// </summary>
internal static class HstsConfiguration
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(365);

    public static void Configure(HstsOptions options, IConfiguration configuration)
    {
        options.MaxAge = MaxAge;
        options.Preload = false;
        options.IncludeSubDomains = bool.TryParse(configuration["PocketVault:Hsts:IncludeSubDomains"], out var include) && include;
    }
}
