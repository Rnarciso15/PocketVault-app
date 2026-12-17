// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace PocketVault.Web.Hosting;

/// <summary>
/// <c>X-Forwarded-For/Proto</c> só são respeitados quando o proprietário declara os proxies de confiança em
/// <c>PocketVault:ForwardedHeaders:KnownProxies</c> (endereços) e/ou <c>KnownNetworks</c> (CIDR). Sem configuração não há
/// middleware: no IIS in-process o IP real do cliente já chega em <c>Connection.RemoteIpAddress</c> e aceitar
/// cabeçalhos de qualquer origem permitiria forjar o endereço e escapar a todos os limites. Entradas inválidas impedem o
/// arranque (nunca se ignoram em silêncio); só se consome o último salto (ForwardLimit = 1).
/// </summary>
internal static class ForwardedHeadersConfiguration
{
    public const string SectionName = "PocketVault:ForwardedHeaders";

    public static ForwardedHeadersOptions? Create(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        var proxies = section.GetSection("KnownProxies").GetChildren().Select(item => item.Value).ToArray();
        var networks = section.GetSection("KnownNetworks").GetChildren().Select(item => item.Value).ToArray();
        if (proxies.Length == 0 && networks.Length == 0) return null;

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in proxies)
        {
            if (!IPAddress.TryParse(proxy, out var address))
                throw new InvalidOperationException($"{SectionName}:KnownProxies contains an entry that is not an IP address.");
            options.KnownProxies.Add(address);
        }
        foreach (var network in networks)
        {
            if (!System.Net.IPNetwork.TryParse(network, out var parsed))
                throw new InvalidOperationException($"{SectionName}:KnownNetworks contains an entry that is not a CIDR network.");
            options.KnownIPNetworks.Add(parsed);
        }
        return options;
    }

    public static IApplicationBuilder UsePocketVaultForwardedHeaders(this IApplicationBuilder app, IConfiguration configuration)
    {
        if (Create(configuration) is { } options) app.UseForwardedHeaders(options);
        return app;
    }
}
